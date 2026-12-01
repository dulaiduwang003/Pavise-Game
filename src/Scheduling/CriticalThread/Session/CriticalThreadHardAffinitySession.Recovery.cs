using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed partial class CriticalThreadHardAffinitySession
    {
        private sealed class FullRestoreWrite
        {
            private readonly HardThreadReceipt intent;
            internal bool NativeAttempted;
            internal HardThreadReceipt NativePrevious;

            internal FullRestoreWrite(HardThreadReceipt row) { intent = row.Clone(); }

            internal bool MatchesIntent(HardThreadReceipt row)
            {
                return row.Phase == HardThreadPhase.RestoreIntent && !row.RestorePreviousKnown
                    && row.Thread.Key == intent.Thread.Key && row.Group == intent.Group
                    && row.Captured == intent.Captured && row.Applied == intent.Applied
                    && row.PreviousKnown == intent.PreviousKnown && row.PreviousGroup == intent.PreviousGroup && row.Previous == intent.Previous
                    && row.RestorePreviousGroup == intent.RestorePreviousGroup && row.RestorePrevious == intent.RestorePrevious
                    && row.Detail == intent.Detail;
            }
        }

        private readonly Dictionary<string, FullRestoreWrite> fullRestoreWrites = new Dictionary<string, FullRestoreWrite>(StringComparer.Ordinal);

        internal bool Restore()
        {
            return RestoreInternal(true);
        }

        private void SettleExitedProcess()
        {
            HardThreadJournal settled = journal.Clone();
            bool changed = false;
            foreach (HardThreadReceipt row in settled.Rows)
            {
                if (row.Terminal) continue;
                row.Phase = HardThreadPhase.Gone;
                changed = true;
            }
            if (changed) SaveJournal(settled);
        }

        private bool TryRestoreOrdinaryWorker(HardThreadIdentity thread)
        {
            if (thread == null || plan == null || !plan.RequireWorkerCoverage
                || plan.IsCandidate(thread) || plan.IsWorkerPlacement(thread))
                throw new InvalidOperationException("ordinary worker recovery requires an original worker identity");
            Forget(thread);
            gate.RequireRecovery();
            HardThreadReceipt row = Find(thread);
            if (row == null) return true;
            int index = receiptIndex[thread.Key];
            HardThreadMachine machine = native.ReadMachine();
            if (RestoreReceipt(index, machine, true) == HardThreadRead.Gone)
            {
                row = journal.Rows[index].Clone();
                row.Phase = HardThreadPhase.Gone;
                SaveRecoveryReceipt(index, row, true);
            }
            return Find(thread) == null;
        }

        // A worker may lose write authority while its original identity and receipt still need recovery.
        private HardThreadRead RestoreReceipt(int index, HardThreadMachine machine, bool ordinaryWorkerOnly)
        {
            if (machine == null || machine.Read == HardThreadRead.Unknown) return HardThreadRead.Unknown;
            if (machine.Read == HardThreadRead.Gone) return HardThreadRead.Gone;
            HardThreadReceipt row = journal.Rows[index].Clone();
            WorkerWrite scopedWrite = ordinaryWorkerOnly ? workerWrite : null;
            FullRestoreWrite fullWrite;
            if (ordinaryWorkerOnly || !fullRestoreWrites.TryGetValue(row.Thread.Key, out fullWrite) || !fullWrite.MatchesIntent(row))
                fullWrite = null;
            HardThreadReceipt nativePrevious = scopedWrite != null ? scopedWrite.NativeRestorePrevious
                : fullWrite != null ? fullWrite.NativePrevious : null;
            // 恢复返回值已确认时只补写账本，不再调用原生接口。
            if (row.Phase == HardThreadPhase.RestoreIntent && nativePrevious != null)
            {
                row = nativePrevious.Clone();
                SaveRecoveryReceipt(index, row, ordinaryWorkerOnly);
            }
            HardThreadObserved observed = native.ReadThread(row.Thread);
            if (observed == null) return HardThreadRead.Known;
            if (observed.Read == HardThreadRead.Gone)
            {
                row.Phase = HardThreadPhase.Gone;
                SaveRecoveryReceipt(index, row, ordinaryWorkerOnly);
                return HardThreadRead.Known;
            }
            if (observed.Read != HardThreadRead.Known || !observed.CpuSetsEmpty || !machine.CpuSetsEmpty)
                return HardThreadRead.Known;
            if (ordinaryWorkerOnly && !CorrectionScopeKnown(machine)) return HardThreadRead.Known;
            if (!row.PreviousKnown)
            {
                if (row.Detail == OrdinaryWorkerReceipt && row.Phase == HardThreadPhase.ApplyIntent
                    && observed.Group == row.Group && machine.GroupCount == 1 && machine.Group == row.Group
                    && row.Captured != row.Applied && (row.Captured & ~machine.ProcessMask) == 0 && observed.Mask == row.Captured)
                {
                    row.Phase = HardThreadPhase.NotApplied;
                    SaveRecoveryReceipt(index, row, ordinaryWorkerOnly);
                }
                return HardThreadRead.Known;
            }
            // 只有同一会话确认尚未调用恢复写入，才能沿用已落盘意图继续。
            bool restoreNotAttempted = scopedWrite != null ? !scopedWrite.NativeRestoreAttempted
                : fullWrite != null && !fullWrite.NativeAttempted;
            if (row.Phase == HardThreadPhase.RestoreIntent && !row.RestorePreviousKnown && !restoreNotAttempted)
            {
                if (row.Detail == OrdinaryWorkerReceipt && machine.GroupCount == 1 && machine.Group == row.PreviousGroup
                    && observed.Group == row.PreviousGroup && observed.Mask == row.Previous
                    && (row.Previous & ~machine.ProcessMask) == 0)
                {
                    row.Phase = HardThreadPhase.Restored;
                    SaveRecoveryReceipt(index, row, ordinaryWorkerOnly);
                }
                return HardThreadRead.Known;
            }
            if (row.RestorePreviousKnown)
            {
                bool sameRestoreMask = row.RestorePreviousGroup == row.Group && row.RestorePrevious == row.Applied;
                ulong previous = sameRestoreMask ? row.Previous : row.RestorePrevious;
                ushort group = sameRestoreMask ? row.PreviousGroup : row.RestorePreviousGroup;
                if (observed.Group == group && observed.Mask == previous)
                {
                    row.Phase = HardThreadPhase.Restored;
                    SaveRecoveryReceipt(index, row, ordinaryWorkerOnly);
                }
                return HardThreadRead.Known;
            }
            if (observed.Group == row.PreviousGroup && observed.Mask == row.Previous)
            {
                row.Phase = HardThreadPhase.Restored;
                SaveRecoveryReceipt(index, row, ordinaryWorkerOnly);
                return HardThreadRead.Known;
            }
            if (observed.Group != row.Group || observed.Mask != row.Applied || row.PreviousGroup != machine.Group
                || (row.Previous & ~machine.ProcessMask) != 0) return HardThreadRead.Known;

            gate.RequireRecovery();
            if (row.Phase != HardThreadPhase.RestoreIntent)
            {
                row.Phase = HardThreadPhase.RestoreIntent;
                row.RestorePreviousKnown = false;
                if (scopedWrite != null)
                {
                    scopedWrite.NativeRestoreAttempted = false;
                    scopedWrite.NativeRestorePrevious = null;
                }
                else if (!ordinaryWorkerOnly)
                {
                    fullWrite = new FullRestoreWrite(row);
                    fullRestoreWrites[row.Thread.Key] = fullWrite;
                }
                SaveRecoveryReceipt(index, row, ordinaryWorkerOnly);
            }
            observed = native.ReadThread(row.Thread);
            machine = native.ReadMachine();
            if (machine != null && machine.Read == HardThreadRead.Gone) return HardThreadRead.Gone;
            if (observed == null || observed.Read != HardThreadRead.Known || observed.Group != row.Group
                || observed.Mask != row.Applied || !observed.CpuSetsEmpty || machine == null || machine.Read != HardThreadRead.Known
                || machine.GroupCount != 1 || machine.Group != row.PreviousGroup || !machine.CpuSetsEmpty
                || (row.Previous & ~machine.ProcessMask) != 0 || (ordinaryWorkerOnly && !CorrectionScopeKnown(machine)))
            {
                row.Phase = HardThreadPhase.Applied;
                SaveRecoveryReceipt(index, row, ordinaryWorkerOnly);
                return HardThreadRead.Known;
            }
            lastOperationNativeAttempt = true;
            if (scopedWrite != null) scopedWrite.NativeRestoreAttempted = true;
            if (fullWrite != null) fullWrite.NativeAttempted = true;
            ushort previousGroup;
            ulong previousMask;
            if (native.Set(row.Thread, row.PreviousGroup, row.Previous, out previousGroup, out previousMask))
            {
                row.RestorePreviousKnown = true;
                row.RestorePreviousGroup = previousGroup;
                row.RestorePrevious = previousMask;
                row.Phase = HardThreadPhase.RestorePreviousRecorded;
                if (scopedWrite != null) scopedWrite.NativeRestorePrevious = row.Clone();
                if (fullWrite != null) fullWrite.NativePrevious = row.Clone();
                SaveRecoveryReceipt(index, row, ordinaryWorkerOnly);
                observed = native.ReadThread(row.Thread);
                if (previousGroup == row.Group && previousMask == row.Applied && observed != null
                    && observed.Read == HardThreadRead.Known && observed.Group == row.PreviousGroup && observed.Mask == row.Previous
                    && (!ordinaryWorkerOnly || (observed.CpuSetsEmpty && CorrectionScopeKnown(native.ReadMachine()))))
                {
                    row.Phase = HardThreadPhase.Restored;
                    SaveRecoveryReceipt(index, row, ordinaryWorkerOnly);
                }
            }
            return HardThreadRead.Known;
        }

        // 普通线程整批还原 先逐条改回并读回 再一次落盘 中途崩溃时账上仍是已接管 下次照原值继续
        // 读不到 被改过或写不进的行不动 留给后面的逐条流程
        private void RestoreOrdinaryBatch()
        {
            if (!journal.Rows.Exists(row => !row.Terminal && row.Detail == OrdinaryWorkerReceipt)) return;
            HardThreadMachine machine = native.ReadMachine();
            if (machine == null || machine.Read != HardThreadRead.Known || machine.GroupCount != 1 || !machine.CpuSetsEmpty) return;
            gate.RequireRecovery();
            HardThreadJournal settled = journal.Clone();
            int changed = 0;
            foreach (HardThreadReceipt row in settled.Rows)
            {
                if (row.Terminal || row.Detail != OrdinaryWorkerReceipt || !row.PreviousKnown || row.RestorePreviousKnown
                    || row.Phase == HardThreadPhase.RestoreIntent || row.PreviousGroup != machine.Group
                    || (row.Previous & ~machine.ProcessMask) != 0 || PendingWorkerWrite(row.Thread) != null
                    || fullRestoreWrites.ContainsKey(row.Thread.Key)) continue;
                try { if (RestoreOrdinaryRow(row)) changed++; }
                catch (ObjectDisposedException) { throw; }
                // 单条读写异常不影响其他线程 这一行留给逐条流程
                catch (Exception error) { Logger.RepeatedInfo("render-clear-core-worker-restore", error.Message + ThreadFact(row.Thread, null)); }
            }
            if (changed != 0) SaveJournal(settled);
        }

        private bool RestoreOrdinaryRow(HardThreadReceipt row)
        {
            HardThreadObserved observed = native.ReadThread(row.Thread);
            if (observed == null || observed.Read == HardThreadRead.Unknown) return false;
            if (observed.Read == HardThreadRead.Gone) { row.Phase = HardThreadPhase.Gone; return true; }
            if (!observed.CpuSetsEmpty) return false;
            if (observed.Group != row.PreviousGroup || observed.Mask != row.Previous)
            {
                if (observed.Group != row.Group || observed.Mask != row.Applied) return false;
                lastOperationNativeAttempt = true;
                ushort group;
                ulong mask;
                if (!native.Set(row.Thread, row.PreviousGroup, row.Previous, out group, out mask)) return false;
                if (group != row.Group || mask != row.Applied)
                {
                    // 读和写之间被别人改过 记下被覆盖的值 交给逐条流程
                    row.RestorePreviousKnown = true;
                    row.RestorePreviousGroup = group;
                    row.RestorePrevious = mask;
                    row.Phase = HardThreadPhase.RestorePreviousRecorded;
                    return true;
                }
                observed = native.ReadThread(row.Thread);
                if (observed == null || observed.Read != HardThreadRead.Known || observed.Group != row.PreviousGroup
                    || observed.Mask != row.Previous) return false;
            }
            row.Phase = HardThreadPhase.Restored;
            return true;
        }

        private void SaveRecoveryReceipt(int index, HardThreadReceipt row, bool ordinaryWorkerOnly)
        {
            HardThreadJournal next = journal.Clone();
            next.Rows[index] = row.Clone();
            if (ordinaryWorkerOnly) CommitIsolatedWorkerJournal(next);
            else SaveJournal(next);
            if (!ordinaryWorkerOnly && row.Terminal) fullRestoreWrites.Remove(row.Thread.Key);
        }

        private bool RestoreInternal(bool resetOperation)
        {
            if (disposed)
            {
                throw new ObjectDisposedException("hard thread session");
            }
            try
            {
                using (gate.EnterUse())
                {
                    try
                    {
                        if (disposed)
                        {
                            return false;
                        }
                        if (resetOperation)
                        {
                            BeginOperation();
                        }
                        lock (factsGate)
                        {
                            verified.Clear();
                        }
                        gate.RequireRecovery();
                        if (independentRenderPlacement && WorkerRecoveryPending)
                        {
                            if (!ObserveIsolatedWorkerCommit())
                                throw new InvalidOperationException("ordinary worker journal commit is unverified before restoring the session");
                            ResolveOrdinaryWorkerWrite(AutoCores.NowTicks, force: true);
                            if (!ObserveIsolatedWorkerCommit())
                                throw new InvalidOperationException("ordinary worker journal commit is unverified after settling its write");
                        }
                        Reload();
                        // 优先级已独立结清且没有亲和性恢复义务时 不用选核拓扑阻止空账本关闭
                        if (Pending())
                        {
                            HardThreadMachine machine = native.ReadMachine();
                            if (machine == null || machine.Read == HardThreadRead.Unknown)
                                throw new InvalidOperationException("original process identity is unknown");
                            if (machine.Read == HardThreadRead.Gone)
                            {
                                SettleExitedProcess();
                                rendererApplyCommit = null;
                            }
                            else ReconcileRendererApplyPrevious();
                        }
                        RestoreOrdinaryBatch();
                        for (int rowsIndex = journal.Rows.Count - 1; rowsIndex >= 0; rowsIndex--)
                        {
                            HardThreadReceipt row = journal.Rows[rowsIndex];
                            // 已知的原生前值尚未落盘时，不用较弱的当前范围观察结算该线程。
                            if (row.Terminal || HasUnpersistedOrdinaryWorkerPrevious(row)) continue;
                            if (RestoreReceipt(rowsIndex, native.ReadMachine(), false) == HardThreadRead.Gone)
                            {
                                SettleExitedProcess();
                                break;
                            }
                        }
                        bool settled = !Pending();
                        Status = (settled ? HardThreadStatus.Stopped : HardThreadStatus.RecoveryPending);
                        Detail = settled ? Logger.Text("原归属写入已恢复，或原目标已退出", "original ownership writes restored, or the original target exited")
                            : Logger.Text("恢复尚未结清；原值未知或外部冲突时保留现场；", "restore not yet settled; current state kept when the original value is unknown or externally contested; ") + PendingRecoveryFacts();
                        if (resetOperation)
                        {
                            lastFailureKind = ((!settled) ? HardThreadFailureKind.RecoveryPending : HardThreadFailureKind.None);
                        }
                        if (settled)
                        {
                            plan = null;
                            workerWrite = null;
                            workerBatch.Clear();
                            workerCommit = null;
                            nextWorkerRecovery = 0;
                            workerRecoveryDetail = "";
                            fullRestoreWrites.Clear();
                        }
                        return settled;
                    }
                    catch (Exception ex)
                    {
                        Detail = ex.Message;
                        Status = HardThreadStatus.RecoveryPending;
                        if (resetOperation)
                        {
                            lastFailureKind = HardThreadFailureKind.RecoveryPending;
                        }
                        return false;
                    }
                    finally
                    {
                        PruneTransientReads();
                    }
                }
            }
            catch (Exception ex2)
            {
                Detail = ex2.Message;
                Status = HardThreadStatus.RecoveryPending;
                if (resetOperation)
                {
                    lastFailureKind = HardThreadFailureKind.RecoveryPending;
                }
                return false;
            }
        }

        private string PendingRecoveryFacts()
        {
            var facts = new List<string>();
            int pending = 0;
            // 只展示已保存的恢复证据 不为诊断额外查询目标 也不扩大恢复次数
            foreach (HardThreadReceipt row in journal.Rows)
            {
                if (row.Terminal) continue;
                pending++;
                if (facts.Count >= 3) continue;
                facts.Add(Logger.Text("线程=", "thread=") + row.Thread.Tid + "/" + row.Thread.Creation + Logger.Text(" 阶段=", " phase=") + row.Phase
                    + Logger.Text(" 采集原值=0x", " capturedOriginal=0x") + row.Captured.ToString("X") + Logger.Text(" 本方目标=0x", " ownTarget=0x") + row.Applied.ToString("X")
                    + Logger.Text(" 写前原值=", " preWriteValue=") + (row.PreviousKnown ? row.PreviousGroup + "/0x" + row.Previous.ToString("X") : Logger.Text("未知", "unknown"))
                    + Logger.Text(" 恢复写前值=", " restorePreWriteValue=") + (row.RestorePreviousKnown ? row.RestorePreviousGroup + "/0x" + row.RestorePrevious.ToString("X") : Logger.Text("未确认", "unconfirmed")));
            }
            return Logger.Text("待恢复=", "pendingRestore=") + pending + Logger.Text("；", "; ") + string.Join(" | ", facts.ToArray());
        }

        // 回执全部结清时随会话一起删除 否则留给下次启动接管
        public void Dispose()
        {
            using (gate.EnterUse())
            {
                if (resourcesClosed)
                {
                    return;
                }
                disposed = true;
                lock (factsGate)
                {
                    verified.Clear();
                }
                if (Pending())
                {
                    Status = HardThreadStatus.RecoveryPending;
                    Detail = "unrestored original ledger retained on disposal";
                }
                List<Exception> list = new List<Exception>();
                if (!nativeClosed)
                {
                    try
                    {
                        native.Dispose();
                        nativeClosed = true;
                    }
                    catch (Exception item)
                    {
                        list.Add(item);
                    }
                }
                if (!storeClosed)
                {
                    try
                    {
                        HardThreadFileStore fileStore = store as HardThreadFileStore;
                        if (fileStore != null && !Pending()) fileStore.RemoveSettled(gate.Target);
                        store.Dispose();
                        storeClosed = true;
                    }
                    catch (Exception item2)
                    {
                        list.Add(item2);
                    }
                }
                resourcesClosed = nativeClosed && storeClosed;
                if (list.Count <= 0)
                {
                    return;
                }
                throw new AggregateException("original hard affinity resource closure is incomplete", list);
            }
        }

    }
}
