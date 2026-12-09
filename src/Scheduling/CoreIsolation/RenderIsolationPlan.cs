using System.Linq;

namespace PaviseApp
{
    // 渲染线程固定后的整核避让容量判定
    internal static class RenderIsolationPlan
    {
        // 清核后须至少剩两颗物理核 容量不足时仅保留固定与提优
        internal static bool LeavesRoomForOthers(ulong allowed, ulong[] physicalCores, ulong reservedCores)
        {
            if (allowed == 0 || physicalCores == null) return false;
            return physicalCores.Count(core => (core & reservedCores) == 0 && (core & allowed) != 0) >= 2;
        }
    }
}
