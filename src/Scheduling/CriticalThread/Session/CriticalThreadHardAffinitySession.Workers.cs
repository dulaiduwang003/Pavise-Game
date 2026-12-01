using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed partial class CriticalThreadHardAffinitySession
    {
        private const string OrdinaryWorkerReceipt = "ordinary core clearing";

        private sealed class WorkerWrite
        {
            internal readonly HardThreadIdentity Thread;
            internal bool NativeAttempted;
            internal HardThreadReceipt NativePrevious;
            internal bool NativeRestoreAttempted;
            internal HardThreadReceipt NativeRestorePrevious;

            internal WorkerWrite(HardThreadIdentity thread) { Thread = thread; }
        }

        private sealed class WorkerJournalCommit
        {
            internal readonly HardThreadJournal Original, Next;

            internal WorkerJournalCommit(HardThreadJournal original, HardThreadJournal next)
            { Original = original; Next = next; }
        }

        private bool independentRenderPlacement;
        private volatile WorkerWrite workerWrite;
        // 整批清核里还没结清的写入 结清或确认后移除
        private readonly List<WorkerWrite> workerBatch = new List<WorkerWrite>();
        private volatile WorkerJournalCommit workerCommit;
        private long nextWorkerRecovery;
        private volatile string workerRecoveryDetail = "";

        internal bool WorkerRecoveryPending { get { return workerWrite != null || workerCommit != null || workerBatch.Count != 0; } }
        internal string WorkerRecoveryDetail { get { return workerRecoveryDetail; } }

        private bool IsIndependentOrdinaryWorker(HardThreadIdentity thread)
        {
            return independentRenderPlacement && plan != null && !plan.IsCandidate(thread) && !plan.IsWorkerPlacement(thread);
        }

        private void ForgetIndependentRenderer()
        {
            if (!independentRenderPlacement || plan == null) return;
            foreach (HardThreadChoice choice in plan.Choices) Forget(choice.Thread);
        }

        private bool RuntimeScopePending(HardThreadMachine machine, string detail)
        {
            ForgetIndependentRenderer();
            if (machine != null && machine.Read == HardThreadRead.Gone) runtimeThreadHasExited = true;
            if (independentRenderPlacement && machine != null && machine.Read == HardThreadRead.Known)
                Status = HardThreadStatus.RecoveryPending;
            return RuntimePending(detail);
        }

        private bool VerifyRenderForWorkers()
        {
            if (!HasActiveOriginalPlan(plan) || runtimeThreadHasExited || workerCommit != null) return false;
            HardThreadChoice renderer = plan.Choices[0];
            HardThreadObserved observed;
            try
            {
                HardThreadMachine scope = ReadWriteScope();
                if (!RuntimeScopeKnown(scope)) return RuntimeScopePending(scope, "process scope unverified during worker placement");
                var reads = native as IHardThreadPlacementReads;
                observed = reads == null ? native.ReadThread(renderer.Thread) : reads.ReadPlacement(renderer.Thread);
            }
            catch (ObjectDisposedException) { throw; }
            catch (Exception error)
            {
                Forget(renderer.Thread);
                return RuntimePending("render placement unavailable during worker placement: " + error.Message);
            }
            HardThreadReceipt placement = FindPlacement(renderer.Thread);
            if (placement == null || RuntimePlacementReadFailure(placement, observed) != null || observed.Mask != renderer.Mask)
            {
                if (observed != null && observed.Read == HardThreadRead.Gone) runtimeThreadHasExited = true;
                Forget(renderer.Thread);
                return RuntimePending("original render placement unverified during worker placement" + ThreadFact(renderer.Thread, observed));
            }
            Confirm(placement);
            return true;
        }

        private bool AdmitRenderWorkers(HardThreadIdentity[] threads, HardThreadCoverage coverage)
        {
            if (WorkerRecoveryPending || WorkerReclamationPending)
            {
                Detail = WorkerRecoveryPending ? WorkerRecoveryDetail : WorkerReclamationDetail;
                return false;
            }
            ValidateInput(threads, coverage);
            if (!VerifyRenderForWorkers()) return false;

            var skipped = new HashSet<string>(StringComparer.Ordinal);
            var batch = new List<BatchWorker>();
            bool sharedFailure = false;
            foreach (HardThreadIdentity thread in threads)
            {
                if (plan.IsCandidate(thread)) continue;
                HardThreadReceipt known = FindPlacement(thread);
                if (known != null)
                {
                    if (VerifiedPlacementMask(thread) != known.Applied) skipped.Add(thread.Key);
                    continue;
                }
                if (excludedWorkers.Contains(thread.Key))
                {
                    skipped.Add(thread.Key);
                    continue;
                }

                HardThreadObserved worker;
                try { worker = native.ReadThread(thread); }
                catch (ObjectDisposedException) { throw; }
                catch (Exception error)
                {
                    NoteSkip(error.Message, thread, null);
                    skipped.Add(thread.Key);
                    sharedFailure = !RecordOrdinaryWorkerFailure(thread);
                    if (!sharedFailure) continue;
                    workerRecoveryDetail = LastRuntimeDetail;
                    break;
                }
                if (worker != null && worker.Read == HardThreadRead.Gone) continue;
                if (!ValidWorkerObservation(worker) || plan.MaskFor(thread, worker.Mask) == 0)
                {
                    NoteSkip("ordinary worker range unavailable for core clearing", thread, worker);
                    skipped.Add(thread.Key);
                    sharedFailure = !RecordOrdinaryWorkerFailure(thread);
                    if (!sharedFailure) continue;
                    workerRecoveryDetail = LastRuntimeDetail;
                    break;
                }
                ulong desired = plan.MaskFor(thread, worker.Mask);
                if (desired == worker.Mask)
                {
                    RememberUnchanged(thread, worker);
                    continue;
                }
                batch.Add(new BatchWorker(thread, worker, desired));
            }
            if (!sharedFailure && batch.Count != 0) ApplyOrdinaryWorkers(batch, skipped, out sharedFailure);
            SkippedThreads = skipped.Count;
            RequireForwardAuthority();
            if (!VerifyRenderForWorkers()) return false;
            CompleteApply(coverage != HardThreadCoverage.Complete || SkippedThreads != 0 || WorkerRecoveryPending || sharedFailure);
            if (!WorkerRecoveryPending && !sharedFailure) return true;
            Detail = workerRecoveryDetail;
            return false;
        }

        private bool ValidWorkerObservation(HardThreadObserved worker)
        {
            return worker != null && worker.Read == HardThreadRead.Known && worker.CpuSetsEmpty
                && worker.Group == plan.Group && OriginalMaskAdmissible(worker.Mask);
        }

        private bool RecordOrdinaryWorkerFailure(HardThreadIdentity thread)
        {
            HardThreadMachine scope;
            try { scope = ReadWriteScope(); }
            catch (ObjectDisposedException) { throw; }
            catch (Exception error) { return RuntimeScopePending(null, error.Message); }
            if (!RuntimeScopeKnown(scope)) return RuntimeScopePending(scope, "process scope unverified after ordinary worker failure");
            RejectUnwrittenWorker(thread);
            return true;
        }

        private sealed class BatchWorker
        {
            internal readonly HardThreadReceipt Row;
            internal readonly WorkerWrite Write;
            // Drop 没写过或确认未生效 从账本去掉 Ok 已写入并读回
            internal bool Drop, Ok;

            internal BatchWorker(HardThreadIdentity thread, HardThreadObserved worker, ulong desired)
            {
                // 写前落盘就带上原值 批内任何时刻崩溃都能按原值恢复
                Row = new HardThreadReceipt { Thread = thread, Group = worker.Group, Captured = worker.Mask, Applied = desired,
                    PreviousKnown = true, PreviousGroup = worker.Group, Previous = worker.Mask,
                    Phase = HardThreadPhase.ApplyIntent, Detail = OrdinaryWorkerReceipt };
                Write = new WorkerWrite(thread);
            }
        }

        // 整批清核 先一次记下全部原值 再连续改线程并逐条读回 最后一次落盘确认 中间不写盘
        private void ApplyOrdinaryWorkers(List<BatchWorker> batch, HashSet<string> skipped, out bool sharedFailure)
        {
            sharedFailure = false;
            int room = Math.Max(0, 512 - journal.Rows.Count);
            for (int index = room; index < batch.Count; index++)
            {
                skipped.Add(batch[index].Row.Thread.Key);
                NoteSkip("ordinary worker receipt capacity reached", batch[index].Row.Thread, null);
            }
            if (batch.Count > room) batch.RemoveRange(room, batch.Count - room);
            if (batch.Count == 0) return;

            HardThreadJournal next = journal.Clone();
            foreach (BatchWorker item in batch)
            {
                next.Rows.Add(item.Row);
                workerBatch.Add(item.Write);
            }
            try
            {
                CommitIsolatedWorkerJournal(next);
            }
            catch (ObjectDisposedException) { throw; }
            catch (Exception error)
            {
                // 一个线程都还没写
                sharedFailure = true;
                lastFailureKind = HardThreadFailureKind.WriteOrDurabilityFault;
                workerRecoveryDetail = error.Message;
                foreach (BatchWorker item in batch)
                {
                    Forget(item.Row.Thread);
                    skipped.Add(item.Row.Thread.Key);
                }
                NoteSkip(error.Message, batch[0].Row.Thread, null);
                Logger.RepeatedInfo("render-clear-core-worker-write", workerRecoveryDetail);
                ResolveOrdinaryWorkerWrite(AutoCores.NowTicks);
                return;
            }

            bool stop = false;
            foreach (BatchWorker item in batch)
            {
                if (stop) { item.Drop = true; skipped.Add(item.Row.Thread.Key); continue; }
                WriteBatchWorker(item, skipped, ref sharedFailure, ref stop);
            }

            HardThreadJournal settled = journal.Clone();
            var dropped = new HashSet<string>(StringComparer.Ordinal);
            foreach (BatchWorker item in batch)
            {
                string key = item.Row.Thread.Key;
                if (item.Drop) { dropped.Add(key); continue; }
                HardThreadReceipt row;
                if (item.Write.NativePrevious != null)
                {
                    row = item.Write.NativePrevious.Clone();
                    if (item.Ok) row.Phase = HardThreadPhase.Applied;
                }
                else
                {
                    // 系统拒绝但可能已生效 写前值不可靠 不用采集值猜
                    row = item.Row.Clone();
                    row.PreviousKnown = false;
                    row.PreviousGroup = 0;
                    row.Previous = 0;
                }
                settled.Rows[receiptIndex[key]] = row;
            }
            if (dropped.Count != 0) settled.Rows.RemoveAll(row => !row.Terminal && row.Detail == OrdinaryWorkerReceipt && dropped.Contains(row.Thread.Key));
            try
            {
                CommitIsolatedWorkerJournal(settled);
                foreach (BatchWorker item in batch)
                {
                    if (!item.Ok && !item.Drop) continue;
                    workerBatch.Remove(item.Write);
                    if (item.Ok) Confirm(Find(item.Row.Thread));
                }
            }
            catch (ObjectDisposedException) { throw; }
            catch (Exception error)
            {
                // 账上仍是写前那次的原值 已写的全部撤回
                sharedFailure = true;
                lastFailureKind = HardThreadFailureKind.WriteOrDurabilityFault;
                workerRecoveryDetail = error.Message;
                foreach (BatchWorker item in batch)
                {
                    Forget(item.Row.Thread);
                    skipped.Add(item.Row.Thread.Key);
                }
                NoteSkip(error.Message, batch[0].Row.Thread, null);
                Logger.RepeatedInfo("render-clear-core-worker-write", workerRecoveryDetail);
            }
            ResolveOrdinaryWorkerWrite(AutoCores.NowTicks);
        }

        private void WriteBatchWorker(BatchWorker item, HashSet<string> skipped, ref bool sharedFailure, ref bool stop)
        {
            HardThreadReceipt row = item.Row;
            HardThreadIdentity thread = row.Thread;
            HardThreadObserved refused = null;
            try
            {
                RequireForwardAuthority();
                HardThreadObserved before = ReadOrdinaryWorkerForWrite(thread);
                if (WorkerHasExited(before)) { item.Drop = true; Forget(thread); return; }
                if (!VerifyRenderForWorkers())
                {
                    sharedFailure = stop = item.Drop = true;
                    skipped.Add(thread.Key);
                    workerRecoveryDetail = LastRuntimeDetail;
                    return;
                }
                if (!ValidWorkerObservation(before) || before.Mask != row.Captured)
                    throw WorkerObservationFailure("ordinary worker changed before write" + ThreadFact(thread, before));

                RequireForwardAuthority();
                item.Write.NativeAttempted = true;
                lastOperationNativeAttempt = true;
                ushort previousGroup;
                ulong previous;
                if (!SetOrdinaryWorkerAffinity(row, out previousGroup, out previous))
                {
                    refused = ReadOrdinaryWorkerForWrite(thread);
                    if (WorkerHasExited(refused)) { item.Drop = true; Forget(thread); return; }
                    throw WorkerObservationFailure("ordinary worker affinity write refused" + ThreadFact(thread, refused));
                }

                HardThreadReceipt recorded = row.Clone();
                recorded.PreviousGroup = previousGroup;
                recorded.Previous = previous;
                recorded.Phase = HardThreadPhase.PreviousRecorded;
                item.Write.NativePrevious = recorded;
                HardThreadObserved after = ReadOrdinaryWorkerForWrite(thread);
                if (WorkerHasExited(after)) { item.Drop = true; Forget(thread); return; }
                if (previousGroup != row.Group || previous != row.Captured)
                    throw WorkerObservationFailure("ordinary worker previous affinity changed during write");
                if (!ValidWorkerObservation(after) || after.Mask != row.Applied)
                    throw WorkerObservationFailure("ordinary worker affinity readback unconfirmed" + ThreadFact(thread, after));
                RequireForwardAuthority();
                item.Ok = true;
            }
            catch (ObjectDisposedException) { throw; }
            catch (Exception error)
            {
                Forget(thread);
                skipped.Add(thread.Key);
                // 没写过 或被拒且读回仍是原值 直接去掉 其他情况保留恢复归属并停下本批
                item.Drop = !item.Write.NativeAttempted
                    || refused != null && ValidWorkerObservation(refused) && refused.Mask == row.Captured;
                if (!item.Drop) stop = true;
                var operationError = error as HardThreadOperationException;
                if (operationError != null && operationError.Kind == HardThreadFailureKind.AuthorityUnavailable)
                {
                    sharedFailure = true;
                    ForgetIndependentRenderer();
                }
                else if (operationError != null && operationError.Kind == HardThreadFailureKind.ObservationUnavailable)
                    sharedFailure = !RecordOrdinaryWorkerFailure(thread);
                else
                {
                    sharedFailure = true;
                    lastFailureKind = HardThreadFailureKind.WriteOrDurabilityFault;
                }
                if (sharedFailure) stop = true;
                workerRecoveryDetail = error.Message + ThreadFact(thread, null);
                NoteSkip(error.Message, thread, null);
                Logger.RepeatedInfo("render-clear-core-worker-write", workerRecoveryDetail);
            }
        }

        private static bool WorkerHasExited(HardThreadObserved observed)
        {
            return observed != null && observed.Read == HardThreadRead.Gone;
        }

        private static HardThreadOperationException WorkerObservationFailure(string message)
        {
            return new HardThreadOperationException(HardThreadFailureKind.ObservationUnavailable, message);
        }

        private HardThreadObserved ReadOrdinaryWorkerForWrite(HardThreadIdentity thread)
        {
            try { return native.ReadThread(thread); }
            catch (HardThreadOperationException) { throw; }
            catch (ObjectDisposedException) { throw; }
            catch (Exception error) { throw WorkerObservationFailure(error.Message); }
        }

        private bool SetOrdinaryWorkerAffinity(HardThreadReceipt row, out ushort previousGroup, out ulong previousMask)
        {
            try { return native.Set(row.Thread, row.Group, row.Applied, out previousGroup, out previousMask); }
            catch (HardThreadOperationException) { throw; }
            catch (ObjectDisposedException) { throw; }
            catch (Exception error) { throw WorkerObservationFailure(error.Message); }
        }

        private void PersistOrdinaryWorker(HardThreadReceipt row)
        {
            HardThreadJournal next = journal.Clone();
            next.Rows[receiptIndex[row.Thread.Key]] = row;
            CommitIsolatedWorkerJournal(next);
        }

        private void CommitIsolatedWorkerJournal(HardThreadJournal next)
        {
            var pending = new WorkerJournalCommit(journal, next);
            Dictionary<string, int> nextIndex = IndexReceipts(next);
            try
            {
                SaveJournal(next);
                receiptIndex = nextIndex;
            }
            catch (Exception)
            {
                workerCommit = pending;
                if (ObserveIsolatedWorkerCommit() && ReferenceEquals(journal, next)) return;
                throw;
            }
        }

        private bool ObserveIsolatedWorkerCommit()
        {
            WorkerJournalCommit pending = workerCommit;
            if (pending == null) return true;
            try
            {
                HardThreadJournal current = store.Load(gate.Target);
                Dictionary<string, int> index = IndexReceipts(current);
                if (SameReclamationJournal(current, pending.Next)) journal = pending.Next;
                else if (SameReclamationJournal(current, pending.Original)) journal = pending.Original;
                else return false;
                receiptIndex = index;
                workerCommit = null;
                return true;
            }
            catch (Exception) { return false; }
        }

        private WorkerWrite PendingWorkerWrite(HardThreadIdentity thread)
        {
            WorkerWrite current = workerWrite;
            if (current != null && current.Thread.Key == thread.Key) return current;
            foreach (WorkerWrite write in workerBatch) if (write.Thread.Key == thread.Key) return write;
            return null;
        }

        private bool HasUnpersistedOrdinaryWorkerPrevious(HardThreadReceipt row)
        {
            WorkerWrite pending = PendingWorkerWrite(row.Thread);
            if (pending == null) return false;
            return (row.Phase == HardThreadPhase.ApplyIntent && pending.NativePrevious != null)
                || (row.Phase == HardThreadPhase.RestoreIntent && pending.NativeRestorePrevious != null);
        }

        // 调用方持有原进程门禁。提交结果未知时先恢复共享账本的确定性，再处理单个线程。
        private void ResolveOrdinaryWorkerWrite(long now, bool force = false)
        {
            while ((workerWrite != null || workerBatch.Count != 0) && (force || now >= nextWorkerRecovery))
                if (!ResolveNextOrdinaryWorkerWrite(now)) return;
        }

        private bool ResolveNextOrdinaryWorkerWrite(long now)
        {
            if (workerWrite == null)
            {
                workerWrite = workerBatch[0];
                workerBatch.RemoveAt(0);
            }
            WorkerWrite write = workerWrite;
            nextWorkerRecovery = now + TimeSpan.FromSeconds(30).Ticks;
            try
            {
                if (!ObserveIsolatedWorkerCommit()) return false;
                HardThreadReceipt row = Find(write.Thread);
                if (row != null && row.Phase == HardThreadPhase.ApplyIntent)
                {
                    if (write.NativePrevious != null) PersistOrdinaryWorker(write.NativePrevious);
                    else if (!write.NativeAttempted)
                    {
                        HardThreadReceipt notApplied = row.Clone();
                        notApplied.Phase = HardThreadPhase.NotApplied;
                        PersistOrdinaryWorker(notApplied);
                    }
                }
                if (!TryRestoreOrdinaryWorker(write.Thread)) return false;
                HardThreadJournal next = journal.Clone();
                int removed = next.Rows.RemoveAll(rowItem => rowItem.Thread.Key == write.Thread.Key && rowItem.Terminal);
                if (removed != 0) CommitIsolatedWorkerJournal(next);
                workerWrite = null;
                nextWorkerRecovery = 0;
                return true;
            }
            catch (Exception error)
            {
                workerRecoveryDetail = error.Message + ThreadFact(write.Thread, null);
                return false;
            }
        }
    }
}
