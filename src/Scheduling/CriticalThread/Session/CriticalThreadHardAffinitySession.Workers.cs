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
        private volatile WorkerJournalCommit workerCommit;
        private long nextWorkerRecovery;
        private volatile string workerRecoveryDetail = "";

        internal bool WorkerRecoveryPending { get { return workerWrite != null || workerCommit != null; } }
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
                if (ApplyOrdinaryWorker(thread, worker, desired, out sharedFailure)) continue;

                skipped.Add(thread.Key);
                if (sharedFailure || WorkerRecoveryPending || !RendererPlacementVerified(plan)) break;
            }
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

        private bool ApplyOrdinaryWorker(HardThreadIdentity thread, HardThreadObserved worker, ulong desired, out bool sharedFailure)
        {
            sharedFailure = false;
            var write = new WorkerWrite(thread);
            workerWrite = write;
            var row = new HardThreadReceipt { Thread = thread, Group = worker.Group, Captured = worker.Mask,
                Applied = desired, Phase = HardThreadPhase.ApplyIntent, Detail = OrdinaryWorkerReceipt };
            try
            {
                HardThreadJournal next = journal.Clone();
                next.Rows.Add(row);
                CommitIsolatedWorkerJournal(next);
                RequireForwardAuthority();
                HardThreadObserved before = ReadOrdinaryWorkerForWrite(thread);
                if (WorkerHasExited(before)) return SettleExitedOrdinaryWorker(thread);
                if (!VerifyRenderForWorkers())
                {
                    sharedFailure = true;
                    workerRecoveryDetail = LastRuntimeDetail;
                    ResolveOrdinaryWorkerWrite(AutoCores.NowTicks);
                    return false;
                }
                if (!ValidWorkerObservation(before) || before.Mask != row.Captured)
                    throw WorkerObservationFailure("ordinary worker changed before write" + ThreadFact(thread, before));

                RequireForwardAuthority();
                write.NativeAttempted = true;
                lastOperationNativeAttempt = true;
                ushort previousGroup;
                ulong previous;
                if (!SetOrdinaryWorkerAffinity(row, out previousGroup, out previous))
                {
                    HardThreadObserved refused = ReadOrdinaryWorkerForWrite(thread);
                    if (WorkerHasExited(refused)) return SettleExitedOrdinaryWorker(thread);
                    throw WorkerObservationFailure("ordinary worker affinity write refused" + ThreadFact(thread, refused));
                }

                HardThreadReceipt recorded = row.Clone();
                recorded.PreviousKnown = true;
                recorded.PreviousGroup = previousGroup;
                recorded.Previous = previous;
                recorded.Phase = HardThreadPhase.PreviousRecorded;
                write.NativePrevious = recorded;
                PersistOrdinaryWorker(recorded);
                HardThreadObserved after = ReadOrdinaryWorkerForWrite(thread);
                if (WorkerHasExited(after)) return SettleExitedOrdinaryWorker(thread);
                if (previousGroup != row.Group || previous != row.Captured)
                    throw WorkerObservationFailure("ordinary worker previous affinity changed during write");
                if (!ValidWorkerObservation(after) || after.Mask != row.Applied)
                    throw WorkerObservationFailure("ordinary worker affinity readback unconfirmed" + ThreadFact(thread, after));
                RequireForwardAuthority();

                HardThreadReceipt applied = recorded.Clone();
                applied.Phase = HardThreadPhase.Applied;
                PersistOrdinaryWorker(applied);
                Confirm(applied);
                workerWrite = null;
                return true;
            }
            catch (ObjectDisposedException) { throw; }
            catch (Exception error)
            {
                Forget(thread);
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
                workerRecoveryDetail = error.Message + ThreadFact(thread, worker);
                NoteSkip(error.Message, thread, worker);
                Logger.RepeatedInfo("render-clear-core-worker-write", workerRecoveryDetail);
                ResolveOrdinaryWorkerWrite(AutoCores.NowTicks);
                return false;
            }
        }

        private static bool WorkerHasExited(HardThreadObserved observed)
        {
            return observed != null && observed.Read == HardThreadRead.Gone;
        }

        private bool SettleExitedOrdinaryWorker(HardThreadIdentity thread)
        {
            HardThreadJournal next = journal.Clone();
            next.Rows.RemoveAt(receiptIndex[thread.Key]);
            CommitIsolatedWorkerJournal(next);
            Forget(thread);
            workerWrite = null;
            return true;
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

        private bool HasUnpersistedOrdinaryWorkerPrevious(HardThreadReceipt row)
        {
            WorkerWrite pending = workerWrite;
            if (pending == null || pending.Thread.Key != row.Thread.Key) return false;
            return (row.Phase == HardThreadPhase.ApplyIntent && pending.NativePrevious != null)
                || (row.Phase == HardThreadPhase.RestoreIntent && pending.NativeRestorePrevious != null);
        }

        // 调用方持有原进程门禁。提交结果未知时先恢复共享账本的确定性，再处理单个线程。
        private void ResolveOrdinaryWorkerWrite(long now, bool force = false)
        {
            WorkerWrite write = workerWrite;
            if (write == null || !force && now < nextWorkerRecovery) return;
            nextWorkerRecovery = now + TimeSpan.FromSeconds(30).Ticks;
            try
            {
                if (!ObserveIsolatedWorkerCommit()) return;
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
                if (!TryRestoreOrdinaryWorker(write.Thread)) return;
                HardThreadJournal next = journal.Clone();
                int removed = next.Rows.RemoveAll(rowItem => rowItem.Thread.Key == write.Thread.Key && rowItem.Terminal);
                if (removed != 0) CommitIsolatedWorkerJournal(next);
                workerWrite = null;
                nextWorkerRecovery = 0;
            }
            catch (Exception error)
            {
                workerRecoveryDetail = error.Message + ThreadFact(write.Thread, null);
            }
        }
    }
}
