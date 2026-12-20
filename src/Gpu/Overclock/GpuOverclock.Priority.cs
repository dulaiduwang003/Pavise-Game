using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal static partial class GpuOverclock
    {
        private const int PriorityIntervalMs = 5000;
        private static int priorityDelayMs = PriorityIntervalMs;
        private static string priorityNotice = "";
        private static bool priorityVerified;

        [Flags]
        private enum TuningChange
        {
            None = 0, Core = 1, Minimum = 2, Curve = 4, Mem = 8, Power = 16, Temp = 32, Voltage = 64
        }

        internal static string PriorityNotice { get { lock (sync) return active ? priorityNotice : ""; } }
        internal static string PriorityAlert { get { lock (sync) return active && !priorityVerified ? priorityNotice : ""; } }

        // Fan policy and the laptop's vendor mode remain independent. An instantaneous clock
        // reading cannot verify a lock. Only ADLX supplies both programmed bounds here.
        private static bool PriorityActive
        {
            get
            {
                return active && applied != null && caps != null
                    && (applied.Core.HasValue || applied.Mem.HasValue || applied.Voltage.HasValue
                        || applied.PowerPercent.HasValue || applied.TempLimit.HasValue || applied.VfCurve != null
                        || (caps.Vendor == GpuOcVendor.Amd && applied.LockedCore.HasValue));
            }
        }

        private static int VerificationDelay { get { return PriorityActive ? priorityDelayMs : VerifyIntervalMs; } }

        private static void ClearPriorityNotice()
        {
            priorityDelayMs = PriorityIntervalMs;
            priorityNotice = "";
            priorityVerified = false;
        }

        private static TuningChange ChangedTuning(GpuOcReceipt r, GpuOcState s)
        {
            var changed = TuningChange.None;
            if (r.Core != null && s.HasCore && s.Core != r.Core.Applied) changed |= TuningChange.Core;
            if (r.MinimumCore != null && s.MinimumCore.HasValue && s.MinimumCore != r.MinimumCore.Applied) changed |= TuningChange.Minimum;
            if (r.CurveApplied != null && s.CurveOffsets != null && s.CurveOffsets.Length == r.CurveApplied.Length
                && !SameInts(s.CurveOffsets, r.CurveApplied)) changed |= TuningChange.Curve;
            if (r.Mem != null && s.HasMem && s.Mem != r.Mem.Applied) changed |= TuningChange.Mem;
            if (r.Power != null && s.HasPower && s.PowerRaw != r.Power.Applied) changed |= TuningChange.Power;
            if (r.Temp != null && s.HasTemp && s.TempLimit != r.Temp.Applied) changed |= TuningChange.Temp;
            if (r.Voltage != null && s.HasVoltage && s.Voltage != r.Voltage.Applied) changed |= TuningChange.Voltage;
            return changed;
        }

        private static string ChangedNames(TuningChange changes)
        {
            var names = new List<string>();
            if ((changes & (TuningChange.Core | TuningChange.Minimum)) != 0) names.Add(PerformancePolicy.Text("核心频率", "Core clock"));
            if ((changes & TuningChange.Curve) != 0) names.Add(PerformancePolicy.Text("电压频率曲线", "Voltage-frequency curve"));
            if ((changes & TuningChange.Mem) != 0) names.Add(PerformancePolicy.Text("显存频率", "Memory clock"));
            if ((changes & TuningChange.Power) != 0) names.Add(PerformancePolicy.Text("功耗上限", "Power limit"));
            if ((changes & TuningChange.Temp) != 0) names.Add(PerformancePolicy.Text("温度上限", "Temperature limit"));
            if ((changes & TuningChange.Voltage) != 0) names.Add(PerformancePolicy.Text("核心电压", "Core voltage"));
            return string.Join(PerformancePolicy.Text("、", ", "), names.ToArray());
        }

        private static bool CheckPriority(GpuOcReceipt receipt, GpuOcState state, TuningChange changes, bool readable)
        {
            if (stopping || fanReleasePending || SuspendReason.Length > 0) return false;
            string previous = priorityNotice;
            if (changes == TuningChange.None)
            {
                if (!readable || previous.Length == 0) return false;
                ClearPriorityNotice();
                nextVerify = NowMs + PriorityIntervalMs;
                return true;
            }

            // Slow down during sustained contention. Retain the original recovery record
            // and the selected profile, including when a driver refuses or delays a write.
            bool verified = false;
            try
            {
                GpuOcState check;
                verified = readable && ReapplyChanged(receipt, state, changes)
                    && ReadUntil(null, s => TuningMatches(receipt, s), out check);
            }
            catch (Exception error)
            {
                Logger.RepeatedInfo("gpu-oc-priority", "Priority write could not be verified: " + error.GetType().Name);
            }
            priorityDelayMs = previous.Length == 0 ? PriorityIntervalMs : Math.Min(VerifyIntervalMs, priorityDelayMs * 2);
            nextVerify = NowMs + priorityDelayMs;
            string list = ChangedNames(changes);
            priorityNotice = string.Format(verified
                ? PerformancePolicy.Text("{0}被改动，已按 Pavise 配置重新应用并核验。", "Changed settings ({0}) were reapplied and verified.")
                : PerformancePolicy.Text("{0}与目标不一致，已保留 Pavise 配置，将继续重试。", "Settings differ ({0}). Pavise kept the targets and will retry."), list);
            priorityVerified = verified;
            if (previous == priorityNotice) return false;
            Logger.RepeatedInfo("gpu-oc-conflict", priorityNotice);
            return true;
        }

        private static bool TuningMatches(GpuOcReceipt r, GpuOcState s)
        {
            return ReadableTuning(r, s) && ChangedTuning(r, s) == TuningChange.None;
        }

        private static bool ReadableTuning(GpuOcReceipt r, GpuOcState s)
        {
            return (r.Core == null || s.HasCore) && (r.Mem == null || s.HasMem)
                && (r.Power == null || s.HasPower) && (r.Temp == null || s.HasTemp)
                && (r.Voltage == null || s.HasVoltage) && (r.MinimumCore == null || s.MinimumCore.HasValue)
                && (r.CurveApplied == null || s.CurveOffsets != null && s.CurveOffsets.Length == r.CurveApplied.Length);
        }

        private static bool ReapplyChanged(GpuOcReceipt r, GpuOcState s, TuningChange changes)
        {
            // Use only the last verified in-memory profile. Do not replay a saved slot or
            // take a new baseline from a conflicting writer. Each target already has a receipt.
            var p = applied;
            if ((changes & TuningChange.Power) != 0 && (!p.PowerPercent.HasValue
                || caps.PowerRawFromPercent(p.PowerPercent.Value) != r.Power.Applied
                || !driver.SetPowerRaw(caps, r.Power.Applied) || !ConfirmPower(r.Power.Applied))) return false;
            if ((changes & TuningChange.Temp) != 0 && (p.TempLimit != r.Temp.Applied
                || !driver.SetTempLimit(caps, p.TempLimit.Value))) return false;
            if ((changes & TuningChange.Voltage) != 0 && (p.Voltage != r.Voltage.Applied
                || !driver.SetVoltage(caps, p.Voltage.Value))) return false;
            if ((changes & (TuningChange.Core | TuningChange.Minimum | TuningChange.Curve)) != 0)
            {
                if (r.CurveApplied != null && !CanRestoreCurve(s.CurveOffsets)) return false;
                if (r.MinimumCore != null)
                {
                    if (caps.Vendor != GpuOcVendor.Amd || !r.LockApplied || r.Core == null
                        || p.LockedCore != r.MinimumCore.Applied || p.LockedCore != r.Core.Applied
                        || !driver.SetLockedCore(caps, p.LockedCore.Value)) return false;
                }
                else if (p.VfCurve != null)
                {
                    int[] offsets = GpuOcProfile.ExpandCurve(p.VfCurve, caps.Curve);
                    if (!SameInts(offsets, r.CurveApplied) || !caps.CurveFits(offsets, false) || !driver.SetCurveOffsets(caps, offsets)) return false;
                }
                else if (r.Core == null || p.Core != r.Core.Applied || !driver.SetCore(caps, p.Core.Value)) return false;
            }
            if ((changes & TuningChange.Mem) != 0 && (p.Mem != r.Mem.Applied
                || !driver.SetMem(caps, p.Mem.Value))) return false;
            return true;
        }
    }
}
