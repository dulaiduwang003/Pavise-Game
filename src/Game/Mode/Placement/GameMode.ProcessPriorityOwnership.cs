using System;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private int WriteOwnedGamePriority(IntPtr handle, int pid, BoostPass pass, Func<int> write)
        {
            const int WriteFault = 29;
            const int Canceled = 995;
            const int Retry = 1237;
            long? observed = ReadBoostAction("GamePriority", handle);
            if (!observed.HasValue) return Retry;
            uint previous = (uint)observed.Value;
            uint applied = pass.PriorityTarget;
            if (BoostPrioritySatisfied(applied, previous)) return 0;

            bool attempted = false;
            try
            {
                // 写入前保存意图 读回核验后保存所有权 当前值已匹配时两者都不创建
                if (!CrashGuard.PrepareBoostPriorityWrite(pid, pass.RendererCreation, previous, applied))
                    return FinishUnwrittenGamePriority(pid, pass, previous, applied, WriteFault);
                if (pass.WriteDenied || stopping || panicReq || pass.IdentityGeneration != boostIdentityGeneration
                    || BoostActionIdentity(handle, pass.RendererCreation) != 0)
                    return FinishUnwrittenGamePriority(pid, pass, previous, applied, Canceled);
                long? fresh = ReadBoostAction("GamePriority", handle);
                if (!fresh.HasValue) return FinishUnwrittenGamePriority(pid, pass, previous, applied, Retry);
                if (fresh.Value != previous)
                    return FinishUnwrittenGamePriority(pid, pass, previous, applied, BoostPrioritySatisfied(applied, fresh.Value) ? 0 : Retry);

                attempted = true;
                int status = write();
                // 该回调只执行一次 SetPriorityClass 返回错误即确认调用失败 外部恰好写成相同值也不算本方持有

                if (status != 0)
                    return CrashGuard.CancelUnwrittenBoostPriority(pid, pass.RendererCreation, previous, applied) ? status : WriteFault;
                long? actual = ReadBoostAction("GamePriority", handle);
                if (actual.HasValue && actual.Value == applied)
                    return CrashGuard.CompleteBoostPriorityWrite(pid, pass.RendererCreation, previous, applied) ? 0 : WriteFault;
                if (actual.HasValue && actual.Value == previous)
                {
                    if (!CrashGuard.CancelUnwrittenBoostPriority(pid, pass.RendererCreation, previous, applied)) return WriteFault;
                }
                else if (actual.HasValue && applied == Native.REALTIME_PRIORITY_CLASS && actual.Value == Native.HIGH_PRIORITY_CLASS)
                {
                    // Windows 或权限/Job 将 REALTIME 静默钳位为 HIGH：按实际生效的 HIGH 建账，确保退局时恢复到原优先级
                    uint effectivePriority = (uint)actual.Value;
                    if (!CrashGuard.CancelUnwrittenBoostPriority(pid, pass.RendererCreation, previous, applied)) return WriteFault;
                    if (!CrashGuard.PrepareBoostPriorityWrite(pid, pass.RendererCreation, previous, effectivePriority)) return WriteFault;
                    return CrashGuard.CompleteBoostPriorityWrite(pid, pass.RendererCreation, previous, effectivePriority) ? 0 : WriteFault;
                }
                // 写入成功但读回未知时 保留意图 直到条件恢复完成核验
                return Retry;
            }
            catch
            {
                if (!attempted) FinishUnwrittenGamePriority(pid, pass, previous, applied, WriteFault);
                throw;
            }
        }

        private int FinishUnwrittenGamePriority(int pid, BoostPass pass, uint previous, uint applied, int status)
        {
            bool settled = CrashGuard.CancelUnwrittenBoostPriority(pid, pass.RendererCreation, previous, applied);
            SetBoostActionRecovery(pid, "GamePriority", !settled);
            return settled ? status : 29;
        }
    }
}
