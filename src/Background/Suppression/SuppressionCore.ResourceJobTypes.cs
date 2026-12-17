using System;
using System.Collections.Generic;

namespace PaviseApp
{
    // 普通后台的核心范围和磁盘带宽
    internal sealed class ResourceJobLimits
    {
        // 核心限制 只用处理器组 0 的掩码
        internal ulong Affinity;
        // 每卷请求的带宽上限 单位为字节每秒
        internal long IoBandwidth;
    }

    // 资源 Job 的系统调用都走这个接口 产品启动时注入 测试不注入时资源 Job 整体不启用
    internal interface IResourceJobPlatform
    {
        // 打开目标进程 身份不符或打不开返回 IntPtr.Zero
        IntPtr OpenTarget(int pid, long creation);
        bool SameSession(IntPtr process);
        // 新建命名 Job 再把只读句柄放进目标进程当锚点 目标活着 Job 的名字就一直在
        IntPtr CreateAnchored(string name, IntPtr process, out string reason);
        bool Anchor(IntPtr job, IntPtr process, out string reason);
        // 按名字重开 失败时 error 是系统错误码 2 表示名字已经不在
        IntPtr Open(string name, out int error);
        // 写入核心限制并核验成员 限额和进程亲和性
        bool Apply(IntPtr job, IntPtr process, ResourceJobLimits limits, out string reason);
        // 解除核心限制 保留子进程静默脱离
        bool Clear(IntPtr job, out string reason);
        // 磁盘带宽单独申请 系统接受零值表示解除
        bool SetIoBandwidth(IntPtr job, long bandwidth, out string reason);
        // 0 存活 1 已退出或编号被复用 2 读不到
        int Probe(int pid, long creation);
        void Close(IntPtr handle);
    }

    // 应用家族 同一会话里按父子关系连成一棵树 每轮扫描按快照建一次
    // 向上走到壳进程 Windows 目录下的系统组件或路径读不到的进程为止 切到前台的程序整棵树都不进 Job
    internal sealed class ResourceJobFamilies
    {
        internal static readonly ResourceJobFamilies Empty = new ResourceJobFamilies();
        private const int MaxDepth = 64;
        private readonly Dictionary<int, int> rootOf = new Dictionary<int, int>();
        private readonly Dictionary<int, List<int>> members = new Dictionary<int, List<int>>();

        internal static ResourceJobFamilies Build(IEnumerable<ProcEntry> processes, int session, string windowsRoot)
        {
            var families = new ResourceJobFamilies();
            var byPid = new Dictionary<int, ProcEntry>();
            foreach (ProcEntry process in processes)
                if (process != null && process.Pid > 4 && process.Session == session && process.Creation > 0) byPid[process.Pid] = process;
            foreach (ProcEntry process in byPid.Values)
            {
                ProcEntry root = process, parent;
                // 父进程要比子进程早建 编号被复用的父进程不算
                for (int depth = 0; depth < MaxDepth && root.ParentPid != root.Pid && byPid.TryGetValue(root.ParentPid, out parent)
                    && parent.Creation < root.Creation && !Boundary(parent, windowsRoot); depth++) root = parent;
                families.rootOf[process.Pid] = root.Pid;
                List<int> list;
                if (!families.members.TryGetValue(root.Pid, out list)) families.members[root.Pid] = list = new List<int>();
                list.Add(process.Pid);
            }
            return families;
        }

        private static bool Boundary(ProcEntry process, string windowsRoot)
        {
            return SystemProcessCatalog.IsShellProcess(process.Name) || string.IsNullOrEmpty(process.Path)
                || (!string.IsNullOrEmpty(windowsRoot) && process.Path.StartsWith(windowsRoot, StringComparison.OrdinalIgnoreCase));
        }

        // 同家族的进程 含自己
        internal IEnumerable<int> MembersOf(int pid)
        {
            int root;
            List<int> list;
            if (!rootOf.TryGetValue(pid, out root) || !members.TryGetValue(root, out list)) return new int[0];
            return list;
        }
    }
}
