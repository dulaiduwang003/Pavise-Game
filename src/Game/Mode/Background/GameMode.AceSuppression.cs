using System;

namespace PaviseApp
{
    internal partial class GameMode
    {
        // 逐游戏 ACE 压制 对局循环每轮核对一次 本局游戏开了开关才压 关掉开关 换游戏或退局时归还
        // 不进后台治理 普通后台治理照旧把 ACE 当反作弊保护 ACE 的状态只由 AceSuppression 管
        private void SyncAceSuppression(ProcessSnapshot snapshot)
        {
            PolicySnapshot policy = sessionPolicy;
            bool wanted = enabled && !stopping && active && policy != null && policy.AceSuppression;
            ulong avoid = 0;
            if (wanted && policy.AutoCoresAllowed && policy.ManualCores != null) avoid = policy.ManualCores.GameMask;
            try
            {
                AceSuppression.Sync(wanted, snapshot, avoid);
            }
            catch (Exception error)
            {
                Logger.RepeatedWarn("ace-suppression", Lang.F("log.ace.error", error.GetType().Name + ": " + error.Message));
            }
        }
    }
}
