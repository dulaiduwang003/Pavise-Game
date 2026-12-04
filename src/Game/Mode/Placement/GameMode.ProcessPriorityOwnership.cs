using System;

namespace PaviseApp
{
    internal partial class GameMode
    {
        private struct GamePriorityWrite
        {
            public uint PreviousClass;
            public bool RealtimeReadBackAsHigh;
        }

        private int WriteOwnedGamePriority(IntPtr handle, int pid, BoostPass pass, Func<int> write, out GamePriorityWrite accepted)
        {
            accepted = new GamePriorityWrite();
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
                bool releasedRealtime;
                bool prepared = CrashGuard.PrepareBoostPriorityWrite(pid, pass.RendererCreation, previous, applied, out releasedRealtime);
                if (releasedRealtime)
                {
                    accepted.RealtimeReadBackAsHigh = true;
                    return prepared ? Retry : WriteFault;
                }
                if (!prepared)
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
                    return CrashGuard.ReleaseBoostPriorityWithoutRestore(pid, pass.RendererCreation, previous, applied) ? status : WriteFault;
                accepted.PreviousClass = previous;
                long? actual = ReadBoostAction("GamePriority", handle);
                if (actual.HasValue && actual.Value == applied)
                    return CrashGuard.CompleteBoostPriorityWrite(pid, pass.RendererCreation, previous, applied) ? 0 : WriteFault;
                accepted.RealtimeReadBackAsHigh = applied == Native.REALTIME_PRIORITY_CLASS && actual == Native.HIGH_PRIORITY_CLASS;
                if (actual == previous || accepted.RealtimeReadBackAsHigh)
                {
                    if (!CrashGuard.ReleaseBoostPriorityWithoutRestore(pid, pass.RendererCreation, previous, applied)) return WriteFault;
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
            bool settled = CrashGuard.ReleaseBoostPriorityWithoutRestore(pid, pass.RendererCreation, previous, applied);
            SetBoostActionRecovery(pid, "GamePriority", !settled);
            return settled ? status : 29;
        }
    }
}
