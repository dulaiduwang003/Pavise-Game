using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    internal sealed partial class CriticalThreadHardAffinitySession
    {
        // 接管上次 Pavise 留下的回执 只允许恢复 不授权任何正向写入
        // 原会话的锁随 Pavise 退出释放 能拿到回执写锁就说明原所有者已经不在
        private sealed class HistoricalGate : IHardThreadGate
        {
            private sealed class NoUse : IDisposable
            {
                public void Dispose() { }
            }

            private readonly HardThreadTarget target;

            public HardThreadTarget Target
            {
                get
                {
                    return target;
                }
            }

            public bool AllowWorkers
            {
                get
                {
                    return false;
                }
            }

            internal HistoricalGate(HardThreadTarget original)
            {
                if (original == null)
                {
                    throw new ArgumentNullException("original");
                }
                target = original;
            }

            public IDisposable EnterUse()
            {
                return new NoUse();
            }

            public void RequireActive()
            {
                throw new InvalidOperationException("historical recovery cannot authorize forward writes");
            }

            public void RequireRecovery()
            {
            }
        }

        private sealed class NativeGate : IHardThreadGate
        {
            private readonly GameMode.CriticalThreadTargetLease original;

            internal string OriginalRule { get { return original.OriginalRule; } }

            private readonly HardThreadTarget target;

            public HardThreadTarget Target
            {
                get
                {
                    return target;
                }
            }

            public bool AllowWorkers
            {
                get
                {
                    return original.WorkerAvoidanceAllowed;
                }
            }

            internal NativeGate(GameMode.CriticalThreadTargetLease lease)
            {
                if (lease == null)
                {
                    throw new ArgumentNullException("original");
                }
                original = lease;
                target = new HardThreadTarget(lease.SessionId, lease.ProcessId, lease.ProcessCreation, lease.ExecutablePath, lease.AllowedMask);
            }

            public IDisposable EnterUse()
            {
                return original.EnterUse();
            }

            public void RequireActive()
            {
                original.RequireActive();
            }

            public void RequireRecovery()
            {
                original.RequireRecovery();
            }
        }

        private sealed class CriticalThreadHardAffinityNative : IHardThreadNative, IDisposable, IHardThreadTransientReads, IHardThreadCandidateReads, IHardThreadPlacementReads, IHardThreadPlacementBatchReads
        {
            private struct GroupAffinity
            {
                internal UIntPtr Mask;

                internal ushort Group;

                internal ushort Reserved0;

                internal ushort Reserved1;

                internal ushort Reserved2;
            }

            private readonly HardThreadTarget target;

            // 接管上次留下的回执时只写回原值 写回不在守护登记 否则守护会在 Pavise 退出时把线程改回绑定值
            private readonly bool recoveryOnly;

            private IntPtr process;

            private PlacementBatch placementBatch;

            private sealed class PlacementBatch : IHardThreadPlacementBatch
            {
                private readonly CriticalThreadHardAffinityNative owner;
                private readonly IntPtr originalProcess;
                private readonly int ownerThread;
                private volatile bool closed;

                internal PlacementBatch(CriticalThreadHardAffinityNative owner)
                {
                    this.owner = owner;
                    originalProcess = owner.process;
                    ownerThread = System.Threading.Thread.CurrentThread.ManagedThreadId;
                }

                private bool Current
                {
                    get { return !closed && ownerThread == System.Threading.Thread.CurrentThread.ManagedThreadId
                        && originalProcess != IntPtr.Zero && owner.process == originalProcess
                        && object.ReferenceEquals(System.Threading.Volatile.Read(ref owner.placementBatch), this); }
                }

                internal HardThreadRead Alive()
                {
                    if (!Current) return HardThreadRead.Unknown;
                    uint result = WaitForSingleObject(originalProcess, 0u);
                    return result == 258u ? HardThreadRead.Known : result == 0u ? HardThreadRead.Gone : HardThreadRead.Unknown;
                }

                internal void RequireIdentity()
                {
                    if (!Current || owner.ProcessIdentity() != HardThreadRead.Known)
                        throw new HardThreadOperationException(HardThreadFailureKind.RecoveryPending, "original process identity unavailable during placement audit");
                }

                public HardThreadObserved ReadPlacement(HardThreadIdentity thread)
                {
                    return owner.ReadThreadCore(thread, false, this);
                }

                public void Complete()
                {
                    try { RequireIdentity(); }
                    finally { Dispose(); }
                }

                public void Dispose()
                {
                    closed = true;
                    System.Threading.Interlocked.CompareExchange(ref owner.placementBatch, null, this);
                }
            }

            public IHardThreadPlacementBatch BeginPlacementBatch()
            {
                var batch = new PlacementBatch(this);
                if (System.Threading.Interlocked.CompareExchange(ref placementBatch, batch, null) != null)
                    throw new HardThreadOperationException(HardThreadFailureKind.RecoveryPending, "placement audit already active");
                try { batch.RequireIdentity(); return batch; }
                catch { batch.Dispose(); throw; }
            }

            private bool closeFault;

            private readonly StringBuilder processPath = new StringBuilder(32768);

            private static readonly HardThreadOptionalEntry threadCpuSetMasks = new HardThreadOptionalEntry();

            private static readonly HardThreadOptionalEntry processCpuSetMasks = new HardThreadOptionalEntry();

            private readonly Dictionary<string, IntPtr> threads = new Dictionary<string, IntPtr>(StringComparer.Ordinal);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern IntPtr OpenThread(uint access, bool inherit, int tid);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool CloseHandle(IntPtr handle);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern uint GetProcessIdOfThread(IntPtr handle);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool GetProcessTimes(IntPtr handle, out long born, out long exited, out long kernel, out long user);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool GetThreadTimes(IntPtr handle, out long born, out long exited, out long kernel, out long user);

            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern bool QueryFullProcessImageName(IntPtr handle, uint flags, StringBuilder name, ref int capacity);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool GetProcessAffinityMask(IntPtr handle, out UIntPtr processMask, out UIntPtr systemMask);

            [DllImport("kernel32.dll")]
            private static extern ushort GetActiveProcessorGroupCount();

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint length);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool GetThreadGroupAffinity(IntPtr thread, out GroupAffinity affinity);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern int GetThreadPriority(IntPtr thread);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern uint GetPriorityClass(IntPtr process);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool SetThreadGroupAffinity(IntPtr thread, ref GroupAffinity affinity, out GroupAffinity previous);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool GetThreadSelectedCpuSets(IntPtr thread, [Out] uint[] ids, uint capacity, out uint required);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool GetProcessDefaultCpuSets(IntPtr process, [Out] uint[] ids, uint capacity, out uint required);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool GetThreadSelectedCpuSetMasks(IntPtr thread, [Out] GroupAffinity[] masks, ushort capacity, out ushort required);

            [DllImport("kernel32.dll", SetLastError = true)]
            private static extern bool GetProcessDefaultCpuSetMasks(IntPtr process, [Out] GroupAffinity[] masks, ushort capacity, out ushort required);

            private CriticalThreadHardAffinityNative(HardThreadTarget original, bool recoveryOnly)
            {
#if PAVISE_SELFTEST
                throw new InvalidOperationException("native thread access forbidden in isolated checks");
#endif
                if (IntPtr.Size != 8)
                {
                    throw new NotSupportedException("x64 hard affinity adapter required");
                }
                target = original;
                this.recoveryOnly = recoveryOnly;
                process = OpenProcess(1053696u, false, target.ProcessId);
                if (process == IntPtr.Zero)
                {
                    throw new InvalidOperationException("original process query denied: " + Marshal.GetLastWin32Error());
                }
                try
                {
                    if (ProcessIdentity() == HardThreadRead.Unknown)
                    {
                        throw new InvalidOperationException("original process identity mismatch");
                    }
                }
                catch
                {
                    CloseHandle(process);
                    process = IntPtr.Zero;
                    throw;
                }
            }

            internal static CriticalThreadHardAffinityNative Open(HardThreadTarget original, bool recoveryOnly)
            {
                return new CriticalThreadHardAffinityNative(original, recoveryOnly);
            }

            private HardThreadRead ProcessIdentity()
            {
                if (process == IntPtr.Zero)
                {
                    return HardThreadRead.Unknown;
                }
                switch (WaitForSingleObject(process, 0u))
                {
                case 0u:
                    return HardThreadRead.Gone;
                default:
                    return HardThreadRead.Unknown;
                case 258u:
                {
                    processPath.Length = 0;
                    int capacity = processPath.Capacity;
                    long born;
                    long exited;
                    long kernel;
                    long user;
                    if (!GetProcessTimes(process, out born, out exited, out kernel, out user) || born != target.ProcessCreation || !QueryFullProcessImageName(process, 0u, processPath, ref capacity) || !string.Equals(Path.GetFullPath(processPath.ToString()), target.ExecutablePath, StringComparison.OrdinalIgnoreCase))
                    {
                        return HardThreadRead.Unknown;
                    }
                    return HardThreadRead.Known;
                }
                }
            }

            public HardThreadMachine ReadMachine()
            {
#if PAVISE_SELFTEST
                throw new InvalidOperationException("native machine reads forbidden in isolated checks");
#endif
                HardThreadMachine machine = ReadProcessScope();
                if (machine.Read != HardThreadRead.Known || machine.GroupCount != 1) return machine;
                try { machine.PhysicalCores = PhysicalCores(); }
                catch (Exception error) { machine.Read = HardThreadRead.Unknown; machine.Detail = error.GetType().Name; }
                return machine;
            }

            public HardThreadMachine ReadProcessScope()
            {
                HardThreadMachine hardThreadMachine = new HardThreadMachine();
                hardThreadMachine.Read = HardThreadRead.Unknown;
                hardThreadMachine.Detail = "native process or topology unavailable";
                HardThreadMachine hardThreadMachine2 = hardThreadMachine;
                hardThreadMachine2.Read = ProcessIdentity();
                if (hardThreadMachine2.Read != 0)
                {
                    return hardThreadMachine2;
                }
                try
                {
                    hardThreadMachine2.GroupCount = GetActiveProcessorGroupCount();
                    if (hardThreadMachine2.GroupCount != 1)
                    {
                        hardThreadMachine2.Detail = "multiple processor groups unsupported";
                        return hardThreadMachine2;
                    }
                    UIntPtr processMask;
                    UIntPtr systemMask;
                    if (!GetProcessAffinityMask(process, out processMask, out systemMask) || processMask == UIntPtr.Zero)
                    {
                        hardThreadMachine2.Read = HardThreadRead.Unknown;
                        return hardThreadMachine2;
                    }
                    hardThreadMachine2.ProcessMask = processMask.ToUInt64();
                    hardThreadMachine2.Group = 0;
                    bool empty;
                    bool empty2;
                    if (!CpuSetIdsEmpty(process, false, out empty) || !CpuSetMasksEmpty(process, false, out empty2))
                    {
                        hardThreadMachine2.Read = HardThreadRead.Unknown;
                        return hardThreadMachine2;
                    }
                    hardThreadMachine2.CpuSetsEmpty = empty && empty2;
                    try
                    {
                        uint priority = GetPriorityClass(process);
                        if (priority != 0) { hardThreadMachine2.ProcessPriorityClass = priority; hardThreadMachine2.ProcessPriorityClassKnown = true; }
                    }
                    catch { }
                    return hardThreadMachine2;
                }
                catch (Exception ex)
                {
                    hardThreadMachine2.Read = HardThreadRead.Unknown;
                    hardThreadMachine2.Detail = ex.GetType().Name;
                    return hardThreadMachine2;
                }
            }

            private static ulong[] PhysicalCores()
            {
                uint length = 0u;
                if (GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref length) || Marshal.GetLastWin32Error() != 122 || length < 48 || length > 1048576)
                {
                    throw new InvalidDataException("bounded native physical topology required");
                }
                IntPtr intPtr = Marshal.AllocHGlobal((int)length);
                try
                {
                    uint length2 = length;
                    if (!GetLogicalProcessorInformationEx(0, intPtr, ref length2) || length2 > length)
                    {
                        throw new InvalidDataException("physical topology changed");
                    }
                    int i = 0;
                    List<ulong> list = new List<ulong>();
                    int physicalCoresValue;
                    for (; i < length2; i += physicalCoresValue)
                    {
                        if (length2 - i < 8)
                        {
                            throw new InvalidDataException("truncated physical record");
                        }
                        IntPtr intPtr2 = IntPtr.Add(intPtr, i);
                        int int32 = Marshal.ReadInt32(intPtr2);
                        physicalCoresValue = Marshal.ReadInt32(intPtr2, 4);
                        if (int32 != 0 || physicalCoresValue < 48 || physicalCoresValue > length2 - i || Marshal.ReadInt16(intPtr2, 30) != 1)
                        {
                            throw new InvalidDataException("unsupported physical record");
                        }
                        GroupAffinity groupAffinity = (GroupAffinity)Marshal.PtrToStructure(IntPtr.Add(intPtr2, 32), typeof(GroupAffinity));
                        if (groupAffinity.Group != 0 || groupAffinity.Mask == UIntPtr.Zero)
                        {
                            throw new InvalidDataException("unsupported physical group");
                        }
                        list.Add(groupAffinity.Mask.ToUInt64());
                    }
                    if (i != length2 || list.Count == 0)
                    {
                        throw new InvalidDataException("empty physical topology");
                    }
                    return list.ToArray();
                }
                finally
                {
                    Marshal.FreeHGlobal(intPtr);
                }
            }

            private static bool CpuSetIdsEmpty(IntPtr handle, bool thread, out bool empty)
            {
                empty = false;
                uint required;
                bool threadSelectedCpuSets = (thread ? GetThreadSelectedCpuSets(handle, null, 0u, out required) : GetProcessDefaultCpuSets(handle, null, 0u, out required));
                if ((!threadSelectedCpuSets && Marshal.GetLastWin32Error() != 122) || required > 4096)
                {
                    return false;
                }
                if (required == 0)
                {
                    empty = threadSelectedCpuSets;
                    return threadSelectedCpuSets;
                }
                uint[] ids = new uint[required];
                uint required2;
                if (!(thread ? GetThreadSelectedCpuSets(handle, ids, required, out required2) : GetProcessDefaultCpuSets(handle, ids, required, out required2)) || required2 > required)
                {
                    return false;
                }
                empty = required2 == 0;
                return true;
            }

            private static bool CpuSetMasksEmpty(IntPtr handle, bool thread, out bool empty)
            {
                bool observedEmpty = false, unsupported;
                HardThreadOptionalEntry entry = thread ? threadCpuSetMasks : processCpuSetMasks;
                bool read = entry.TryInvoke(delegate { return ReadCpuSetMasks(handle, thread, out observedEmpty); }, out unsupported);
                empty = unsupported || observedEmpty;
                return read;
            }

            private static bool ReadCpuSetMasks(IntPtr handle, bool thread, out bool empty)
            {
                empty = false;
                    ushort required;
                    bool threadSelectedCpuSetMasks = (thread ? GetThreadSelectedCpuSetMasks(handle, null, 0, out required) : GetProcessDefaultCpuSetMasks(handle, null, 0, out required));
                    if ((!threadSelectedCpuSetMasks && Marshal.GetLastWin32Error() != 122) || required > 64)
                    {
                        return false;
                    }
                    if (required == 0)
                    {
                        empty = threadSelectedCpuSetMasks;
                        return threadSelectedCpuSetMasks;
                    }
                    GroupAffinity[] masks = new GroupAffinity[required];
                    ushort required2;
                    if (!(thread ? GetThreadSelectedCpuSetMasks(handle, masks, required, out required2) : GetProcessDefaultCpuSetMasks(handle, masks, required, out required2)) || required2 > required)
                    {
                        return false;
                    }
                    empty = required2 == 0;
                    return true;
            }

            private IntPtr OriginalThread(HardThreadIdentity thread)
            {
                bool ignored;
                return OriginalThread(thread, out ignored);
            }

            private IntPtr OriginalThread(HardThreadIdentity thread, out bool gone)
            {
                gone = false;
                IntPtr value;
                if (threads.TryGetValue(thread.Key, out value))
                {
                    return value;
                }
                value = OpenThread(1050656u, false, thread.Tid);
                if (value == IntPtr.Zero)
                {
                    if (Marshal.GetLastWin32Error() == 87)
                    {
                        gone = true;
                    }
                    return IntPtr.Zero;
                }
                long born;
                long exited;
                long kernel;
                long user;
                if (GetProcessIdOfThread(value) != target.ProcessId)
                {
                    CloseHandle(value);
                    gone = true;
                    return IntPtr.Zero;
                }
                if (!GetThreadTimes(value, out born, out exited, out kernel, out user))
                {
                    CloseHandle(value);
                    return IntPtr.Zero;
                }
                if (born != thread.Creation)
                {
                    CloseHandle(value);
                    gone = true;
                    return IntPtr.Zero;
                }
                threads.Add(thread.Key, value);
                return value;
            }

            public HardThreadObserved ReadThread(HardThreadIdentity thread)
            {
#if PAVISE_SELFTEST
                throw new InvalidOperationException("native thread reads forbidden in isolated checks");
#endif
                return ReadThreadCore(thread, true);
            }

            public HardThreadObserved ReadPlacement(HardThreadIdentity thread)
            {
                return ReadThreadCore(thread, false);
            }

            private HardThreadObserved ReadThreadCore(HardThreadIdentity thread, bool includePriority)
            {
                return ReadThreadCore(thread, includePriority, null);
            }

            private HardThreadObserved ReadThreadCore(HardThreadIdentity thread, bool includePriority, PlacementBatch batch)
            {
                HardThreadObserved hardThreadObserved = new HardThreadObserved();
                hardThreadObserved.Read = HardThreadRead.Unknown;
                hardThreadObserved.Detail = "original thread identity unknown";
                HardThreadObserved hardThreadObserved2 = hardThreadObserved;
                HardThreadRead processRead = batch == null ? ProcessIdentity() : batch.Alive();
                if (processRead != HardThreadRead.Known)
                {
                    hardThreadObserved2.Detail = Logger.Text("进程身份未确认：", "process identity unconfirmed: ") + processRead;
                    return hardThreadObserved2;
                }
                bool threadGone;
                IntPtr intPtr = OriginalThread(thread, out threadGone);
                if (intPtr == IntPtr.Zero)
                {
                    if (threadGone)
                    {
                        hardThreadObserved2.Read = HardThreadRead.Gone;
                        hardThreadObserved2.Detail = Logger.Text("原线程已退出或 TID 已复用", "original thread exited or TID reused");
                        return hardThreadObserved2;
                    }
                    hardThreadObserved2.Detail = Logger.Text("原线程句柄或创建时间未确认", "original thread handle or creation time unconfirmed");
                    return hardThreadObserved2;
                }
                uint waitResult = WaitForSingleObject(intPtr, 0u);
                switch (waitResult)
                {
                case 0u:
                    hardThreadObserved2.Read = HardThreadRead.Gone;
                    hardThreadObserved2.Detail = Logger.Text("原线程已退出", "original thread exited");
                    return hardThreadObserved2;
                default:
                    hardThreadObserved2.Detail = Logger.Text("线程存活读取未确认：WaitForSingleObject=", "thread liveness read unconfirmed: WaitForSingleObject=") + waitResult;
                    return hardThreadObserved2;
                case 258u:
                    try
                    {
                        GroupAffinity affinity;
                        bool empty;
                        bool empty2;
                        if (!GetThreadGroupAffinity(intPtr, out affinity))
                        {
                            hardThreadObserved2.Detail = Logger.Text("线程范围读取失败：GetThreadGroupAffinity error=", "thread range read failed: GetThreadGroupAffinity error=") + Marshal.GetLastWin32Error();
                            return hardThreadObserved2;
                        }
                        hardThreadObserved2.Group = affinity.Group;
                        hardThreadObserved2.Mask = affinity.Mask.ToUInt64();
                        if (!CpuSetIdsEmpty(intPtr, true, out empty))
                        {
                            hardThreadObserved2.Detail = Logger.Text("线程CPU Sets读取失败：GetThreadSelectedCpuSets", "thread CPU Sets read failed: GetThreadSelectedCpuSets");
                            return hardThreadObserved2;
                        }
                        if (!CpuSetMasksEmpty(intPtr, true, out empty2))
                        {
                            hardThreadObserved2.Detail = Logger.Text("线程CPU Sets读取失败：GetThreadSelectedCpuSetMasks", "thread CPU Sets read failed: GetThreadSelectedCpuSetMasks");
                            return hardThreadObserved2;
                        }
                        hardThreadObserved2.Read = HardThreadRead.Known;
                        hardThreadObserved2.CpuSetsEmpty = empty && empty2;
                        hardThreadObserved2.Detail = Logger.Text("线程范围与CPU Sets已读回", "thread range and CPU Sets read back");
                        if (includePriority) try
                        {
                            int priority = GetThreadPriority(intPtr);
                            if (priority != int.MaxValue) { hardThreadObserved2.ThreadPriorityLevel = priority; hardThreadObserved2.ThreadPriorityKnown = true; }
                        }
                        catch { }
                        return hardThreadObserved2;
                    }
                    catch (Exception ex)
                    {
                        hardThreadObserved2.Detail = ex.GetType().Name;
                        return hardThreadObserved2;
                    }
                }
            }

            public bool Set(HardThreadIdentity thread, ushort group, ulong mask, out ushort previousGroup, out ulong previousMask)
            {
                previousGroup = 0;
                previousMask = 0uL;
#if PAVISE_SELFTEST
                throw new InvalidOperationException("native hard-affinity writes forbidden in isolated checks");
#endif
                if (target.AllowedMask == 0 || ProcessIdentity() != 0 || group != 0 || mask == 0 || GetActiveProcessorGroupCount() != 1)
                {
                    return false;
                }
                IntPtr value;
                if (!threads.TryGetValue(thread.Key, out value) || WaitForSingleObject(value, 0u) != 258)
                {
                    return false;
                }
                // 绑定写入前已在线程回执里落盘 Pavise 中途退出后 游戏退出或 Pavise 重启时按回执写回
                GroupAffinity groupAffinity = default(GroupAffinity);
                groupAffinity.Mask = new UIntPtr(mask);
                groupAffinity.Group = group;
                GroupAffinity affinity = groupAffinity;
                GroupAffinity previous;
                if (!SetThreadGroupAffinity(value, ref affinity, out previous))
                {
                    return false;
                }
                previousGroup = previous.Group;
                previousMask = previous.Mask.ToUInt64();
                return true;
            }

            public bool ReleaseUnowned(string[] retainedIdentities)
            {
#if PAVISE_SELFTEST
                throw new InvalidOperationException("native handle pruning forbidden in isolated checks");
#endif
                HashSet<string> hashSet = new HashSet<string>(retainedIdentities, StringComparer.Ordinal);
                List<string> list = new List<string>();
                bool result = true;
                foreach (string key in threads.Keys)
                {
                    if (!hashSet.Contains(key))
                    {
                        list.Add(key);
                    }
                }
                foreach (string item in list)
                {
                    IntPtr handle = threads[item];
                    threads.Remove(item);
                    if (!CloseHandle(handle))
                    {
                        result = false;
                        closeFault = true;
                    }
                }
                return result;
            }

            public void Dispose()
            {
                bool releaseFailed = false;
                foreach (IntPtr value in threads.Values)
                {
                    if (!CloseHandle(value))
                    {
                        releaseFailed = true;
                    }
                }
                threads.Clear();
                if (process != IntPtr.Zero)
                {
                    if (!CloseHandle(process))
                    {
                        releaseFailed = true;
                    }
                    process = IntPtr.Zero;
                }
                closeFault |= releaseFailed;
                if (closeFault)
                {
                    closeFault = false;
                    throw new InvalidOperationException("some retained hard-affinity handles did not close");
                }
            }
        }

    }
}
