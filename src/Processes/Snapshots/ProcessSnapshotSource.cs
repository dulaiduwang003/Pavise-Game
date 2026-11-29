using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace PaviseApp
{
    internal static class ProcessSnapshotSource
    {
        private sealed class PathCacheEntry
        {
            public long Creation;

            public string Path;

            public int Failures;
            public long NextAttempt;
        }

        private const int SystemProcessInformation = 5;

        private const int StatusInfoLengthMismatch = -1073741820;

        private const int OffsetNextEntry = 0;

        private const int OffsetThreadCount = 4;

        private const int OffsetCreateTime = 32;

        private const int OffsetUserTime = 40;

        private const int OffsetKernelTime = 48;

        private const int OffsetImageNameLength = 56;

        private const int OffsetImageNameBuffer = 64;

        private const int OffsetUniqueProcessId = 80;

        private const int OffsetParentProcessId = 88;

        private const int OffsetSessionId = 100;

        private const int ProcessRecordBytes = 256;

        private const int ThreadRecordBytes = 80;

        private const int OffsetThreadKernelTime = 0;

        private const int OffsetThreadUserTime = 8;

        private const int OffsetThreadCreateTime = 16;

        private const int OffsetThreadProcessId = 40;

        private const int OffsetThreadId = 48;

        private const int MaxSampledThreads = 16384;

        private const int InitialBufferBytes = 1048576;

        private const int BufferHeadroomBytes = 262144;

        private const int MaxBufferBytes = 67108864;

        internal const int ReuseMaxAgeMs = 5000;

        private static readonly object bufferSync = new object();

        private static IntPtr sharedBuffer;

        private static int sharedBufferBytes;

        private static int sharedBufferUsed;

        private static long sharedBufferTakenTicks;
        private static long queryFailureCycle = -1, queryAfter;
        private static int queryFailures;
        private static bool QueryFailed(string reason)
        {
            if (queryFailures < 3) queryFailures++;
            // 快照停了就看不到游戏退出 退局恢复也跟着停 用完预算后降为低频重试 不永久停
            queryAfter = AutoCores.NowTicks + TimeSpan.FromSeconds(queryFailures >= 3 ? 300 : 30).Ticks;
            string detail = Logger.Format("进程快照来源失败，阶段={0} 尝试={1}/3: {2}{3}", "Process snapshot source failed phase={0} attempt={1}/3: {2}{3}", queryFailureCycle, queryFailures, reason, (queryFailures >= 3 ? Logger.Text("；改为每 5 分钟重试", "; retrying every 5 minutes") : ""));
            if (queryFailures >= 3) Logger.RepeatedWarn("process-snapshot-source", detail);
            else Logger.Info(detail);
            return false;
        }

        private static long threadSampleReuses;

        private static readonly object cacheSync = new object();

        private static readonly Dictionary<int, PathCacheEntry> pathCache = new Dictionary<int, PathCacheEntry>();

        private static long pathQueryCount;

        private static ProcessSnapshot cachedSnapshot;

        private static long cachedSnapshotTicks;

        private static int cachedSnapshotSession = -1;

        private static long reuseCount;

        internal static long ThreadSampleReuses
        {
            get
            {
                return Interlocked.Read(ref threadSampleReuses);
            }
        }

        internal static long PathQueryCount
        {
            get
            {
                return Interlocked.Read(ref pathQueryCount);
            }
        }

        internal static int PathCacheSize
        {
            get
            {
                lock (cacheSync)
                {
                    return pathCache.Count;
                }
            }
        }

        internal static long ReuseCount
        {
            get
            {
                return Interlocked.Read(ref reuseCount);
            }
        }

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int cls, IntPtr buffer, int len, out int ret);

        public static ProcessSnapshot Capture()
        {
            return Capture(-1);
        }

        public static ProcessSnapshot Capture(int pathSession)
        {
            return Capture(pathSession, 0);
        }

        public static ProcessSnapshot Capture(int pathSession, int maxAgeMs)
        {
            if (maxAgeMs > 0 && pathSession >= 0)
            {
                lock (cacheSync)
                {
                    long ratio = (DateTime.UtcNow.Ticks - cachedSnapshotTicks) / 10000;
                    if (cachedSnapshot != null && cachedSnapshotSession == pathSession && ratio >= 0 && ratio <= maxAgeMs)
                    {
                        Interlocked.Increment(ref reuseCount);
                        return cachedSnapshot;
                    }
                }
            }
            ProcEntry[] enumerateResult = Enumerate();
            if (enumerateResult == null)
            {
                return null;
            }
            if (pathSession >= 0)
            {
                ResolvePaths(enumerateResult, pathSession);
            }
            else
            {
                PruneCache(enumerateResult);
            }
            ProcessSnapshot result = new ProcessSnapshot(enumerateResult);
            if (pathSession >= 0)
            {
                lock (cacheSync)
                {
                    cachedSnapshot = result;
                    cachedSnapshotTicks = DateTime.UtcNow.Ticks;
                    cachedSnapshotSession = pathSession;
                }
            }
            return result;
        }

        private static ProcEntry[] Enumerate()
        {
            lock (bufferSync)
            {
                try
                {
                    return QuerySharedBufferLocked() ? Parse(sharedBuffer) : null;
                }
                catch
                {
                    return null;
                }
            }
        }

        private static bool QuerySharedBufferLocked()
        {
            long cycle = PerformanceTuning.RecoveryCycleSerial;
            if (cycle > queryFailureCycle) { queryFailureCycle = cycle; queryFailures = 0; queryAfter = 0; }
            if (AutoCores.NowTicks < queryAfter) return false;
            sharedBufferTakenTicks = 0L;
            sharedBufferUsed = 0;
            try
            {
                if (sharedBuffer == IntPtr.Zero)
                {
                    sharedBufferBytes = InitialBufferBytes;
                    sharedBuffer = Marshal.AllocHGlobal(sharedBufferBytes);
                }
                while (true)
                {
                    int ret;
                    int status = NtQuerySystemInformation(SystemProcessInformation, sharedBuffer, sharedBufferBytes, out ret);
                    switch (status)
                    {
                    case 0:
                        sharedBufferUsed = ((ret > 0 && ret <= sharedBufferBytes) ? ret : sharedBufferBytes);
                        sharedBufferTakenTicks = AutoCores.NowTicks;
                        if (queryFailures != 0) Logger.RepeatedRecovered("process-snapshot-source");
                        queryFailures = 0;
                        queryAfter = 0;
                        return true;
                    default:
                        return QueryFailed("NtQuerySystemInformation status=" + status);
                    case StatusInfoLengthMismatch:
                    {
                        int retOffset = ret + BufferHeadroomBytes;
                        if (retOffset <= sharedBufferBytes)
                        {
                            retOffset = sharedBufferBytes * 2;
                        }
                        if (retOffset > MaxBufferBytes)
                        {
                            return QueryFailed("process buffer exceeds safe capacity");
                        }
                        Marshal.FreeHGlobal(sharedBuffer);
                        sharedBuffer = IntPtr.Zero;
                        sharedBuffer = Marshal.AllocHGlobal(retOffset);
                        sharedBufferBytes = retOffset;
                        break;
                    }
                    }
                }
            }
            catch (Exception error)
            {
                if (sharedBuffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(sharedBuffer);
                    sharedBuffer = IntPtr.Zero;
                    sharedBufferBytes = 0;
                }
                return QueryFailed(error.GetType().Name);
            }
        }

        internal static ThreadTimes SampleThreads(int pid, long creation, int maxAgeMs)
        {
            return ReadThreads(pid, creation, maxAgeMs, true);
        }

        internal static ThreadTimes SampleThreadIdentities(int pid, long creation, int maxAgeMs)
        {
            return ReadThreads(pid, creation, maxAgeMs, false);
        }

        private static ThreadTimes ReadThreads(int pid, long creation, int maxAgeMs, bool includeCpu)
        {
            if (IntPtr.Size != 8 || pid <= 0 || creation <= 0)
            {
                return null;
            }
            lock (bufferSync)
            {
                try
                {
                    long remainingNowTicks = AutoCores.NowTicks - sharedBufferTakenTicks;
                    bool cachedSnapshotFresh = maxAgeMs > 0 && sharedBuffer != IntPtr.Zero && sharedBufferTakenTicks > 0 && remainingNowTicks >= 0 && remainingNowTicks <= (long)Math.Min(maxAgeMs, 1500) * 10000L;
                    if (!cachedSnapshotFresh && !QuerySharedBufferLocked())
                    {
                        return null;
                    }
                    if (cachedSnapshotFresh)
                    {
                        Interlocked.Increment(ref threadSampleReuses);
                    }
                    return ParseThreads(sharedBuffer, sharedBufferUsed, pid, creation, sharedBufferTakenTicks, includeCpu);
                }
                catch
                {
                    return null;
                }
            }
        }

        internal static ThreadTimes ParseThreads(IntPtr buffer, int used, int pid, long creation, long taken, bool includeCpu = true)
        {
            int threadsValue;
            for (long iterationIndex = 0L; iterationIndex >= 0 && iterationIndex + ProcessRecordBytes <= used; iterationIndex += threadsValue)
            {
                IntPtr ptr = new IntPtr(buffer.ToInt64() + iterationIndex);
                threadsValue = Marshal.ReadInt32(ptr, OffsetNextEntry);
                if (Marshal.ReadIntPtr(ptr, OffsetUniqueProcessId).ToInt64() == pid)
                {
                    if (Marshal.ReadInt64(ptr, OffsetCreateTime) != creation)
                    {
                        return null;
                    }
                    int int32 = Marshal.ReadInt32(ptr, OffsetThreadCount);
                    long numericValue = iterationIndex + ProcessRecordBytes + (long)int32 * ThreadRecordBytes;
                    if (int32 < 0 || int32 > MaxSampledThreads || numericValue > used || (threadsValue > 0 && numericValue > iterationIndex + threadsValue))
                    {
                        return null;
                    }
                    ThreadTimes threadTimes = new ThreadTimes();
                    threadTimes.Ticks = taken;
                    threadTimes.Creation = creation;
                    threadTimes.Ids = new long[int32];
                    threadTimes.Created = new long[int32];
                    if (includeCpu)
                    {
                        threadTimes.ProcessCpu = Marshal.ReadInt64(ptr, OffsetUserTime) + Marshal.ReadInt64(ptr, OffsetKernelTime);
                        threadTimes.Cpu = new long[int32];
                    }
                    ThreadTimes threadTimes2 = threadTimes;
                    for (int i = 0; i < int32; i++)
                    {
                        IntPtr ptr2 = new IntPtr(ptr.ToInt64() + ProcessRecordBytes + (long)i * ThreadRecordBytes);
                        if (Marshal.ReadIntPtr(ptr2, OffsetThreadProcessId).ToInt64() != pid)
                        {
                            return null;
                        }
                        threadTimes2.Ids[i] = Marshal.ReadIntPtr(ptr2, OffsetThreadId).ToInt64();
                        threadTimes2.Created[i] = Marshal.ReadInt64(ptr2, OffsetThreadCreateTime);
                        if (threadTimes2.Created[i] < 0) return null;
                        if (includeCpu)
                        {
                            threadTimes2.Cpu[i] = Marshal.ReadInt64(ptr2, OffsetThreadKernelTime) + Marshal.ReadInt64(ptr2, OffsetThreadUserTime);
                            if (threadTimes2.Cpu[i] < 0) return null;
                        }
                    }
                    return threadTimes2;
                }
                if (threadsValue <= 0)
                {
                    return null;
                }
            }
            return null;
        }

        private static ProcEntry[] Parse(IntPtr buffer)
        {
            List<ProcEntry> list = new List<ProcEntry>(320);
            IntPtr ptr = buffer;
            while (true)
            {
                int int32 = Marshal.ReadInt32(ptr, OffsetNextEntry);
                int pidValue = Marshal.ReadIntPtr(ptr, OffsetUniqueProcessId).ToInt32();
                if (pidValue > 0)
                {
                    ushort byteLength = (ushort)Marshal.ReadInt16(ptr, OffsetImageNameLength);
                    IntPtr namePtr = Marshal.ReadIntPtr(ptr, OffsetImageNameBuffer);
                    ProcEntry procEntry = new ProcEntry();
                    procEntry.Pid = pidValue;
                    procEntry.ParentPid = Marshal.ReadIntPtr(ptr, OffsetParentProcessId).ToInt32();
                    procEntry.Session = Marshal.ReadInt32(ptr, OffsetSessionId);
                    procEntry.Creation = Marshal.ReadInt64(ptr, OffsetCreateTime);
                    procEntry.Cpu = Marshal.ReadInt64(ptr, OffsetUserTime) + Marshal.ReadInt64(ptr, OffsetKernelTime);
                    procEntry.Name = ReadName(namePtr, byteLength);
                    ProcEntry item = procEntry;
                    list.Add(item);
                }
                if (int32 <= 0)
                {
                    break;
                }
                ptr = new IntPtr(ptr.ToInt64() + int32);
            }
            return list.ToArray();
        }

        private static string ReadName(IntPtr namePtr, ushort byteLength)
        {
            if (namePtr == IntPtr.Zero || byteLength == 0)
            {
                return "";
            }
            string ptrToStringUniResult;
            try
            {
                ptrToStringUniResult = Marshal.PtrToStringUni(namePtr, byteLength / 2);
            }
            catch
            {
                return "";
            }
            if (string.IsNullOrEmpty(ptrToStringUniResult))
            {
                return "";
            }
            if (!ptrToStringUniResult.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return ptrToStringUniResult;
            }
            return ptrToStringUniResult.Substring(0, ptrToStringUniResult.Length - 4);
        }

        private static void ResolvePaths(ProcEntry[] entries, int pathSession)
        {
            HashSet<int> hashSet = new HashSet<int>();
            lock (cacheSync)
            {
                foreach (ProcEntry procEntry in entries)
                {
                    hashSet.Add(procEntry.Pid);
                    if (procEntry.Pid <= 4 || procEntry.Session != pathSession)
                    {
                        continue;
                    }
                    PathCacheEntry value;
                    if (pathCache.TryGetValue(procEntry.Pid, out value) && value.Creation == procEntry.Creation)
                    {
                        procEntry.Path = value.Path;
                        if (value.Path != null || value.Failures >= 3 || DateTime.UtcNow.Ticks < value.NextAttempt) continue;
                    }
                    else value = new PathCacheEntry { Creation = procEntry.Creation };
                    string message = (procEntry.Path = QueryPath(procEntry.Pid));
                    if (message == null)
                    {
                        value.Failures++;
                        value.NextAttempt = DateTime.UtcNow.AddSeconds(30).Ticks;
                        pathCache[procEntry.Pid] = value;
                        Logger.Info(Logger.Format("进程路径读取失败，进程编号={0} 创建时间={1} 尝试={2}/3", "Process path read failed pid={0} birth={1} attempt={2}/3", procEntry.Pid, procEntry.Creation, value.Failures));
                        continue;
                    }
                    pathCache[procEntry.Pid] = new PathCacheEntry
                    {
                        Creation = procEntry.Creation,
                        Path = message
                    };
                }
                DropDeadLocked(hashSet);
            }
        }

        private static void PruneCache(ProcEntry[] entries)
        {
            HashSet<int> hashSet = new HashSet<int>();
            foreach (ProcEntry procEntry in entries)
            {
                hashSet.Add(procEntry.Pid);
            }
            lock (cacheSync)
            {
                DropDeadLocked(hashSet);
            }
        }

        private static void DropDeadLocked(HashSet<int> live)
        {
            if (pathCache.Count == 0)
            {
                return;
            }
            List<int> list = null;
            foreach (int key in pathCache.Keys)
            {
                if (!live.Contains(key))
                {
                    if (list == null)
                    {
                        list = new List<int>();
                    }
                    list.Add(key);
                }
            }
            if (list == null)
            {
                return;
            }
            foreach (int item in list)
            {
                pathCache.Remove(item);
            }
        }

        private static string QueryPath(int pid)
        {
            IntPtr intPtr = Native.OpenProcess(4096, false, pid);
            if (intPtr == IntPtr.Zero)
            {
                return null;
            }
            Interlocked.Increment(ref pathQueryCount);
            try
            {
                return Native.ImagePath(intPtr);
            }
            finally
            {
                Native.CloseHandle(intPtr);
            }
        }
    }
}
