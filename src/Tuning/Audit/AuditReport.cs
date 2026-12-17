using System;
using System.Collections.Generic;

namespace PaviseApp
{
    internal sealed class AuditReport
    {
        public readonly List<AuditRow> Capability = new List<AuditRow>();

        public readonly List<AuditRow> Machine = new List<AuditRow>();

        public readonly List<AuditRow> Persistent = new List<AuditRow>();

        public readonly List<AuditRow> Verdicts = new List<AuditRow>();

        public bool MeasureOk;

        public int MeasureWindowMs;

        public double CpuBusy;

        public bool MemoryCompressionCanEnable;

        internal bool MissingCoreReadings;
        internal const int PointsPerWarning = 5;

        // Only the two primary sections describe independent checks. Capability
        // describes support, and verdicts summarize observations already counted.
        internal sealed class Rating
        {
            internal int? Score;
            internal int Checked;
            internal int Skipped;
            internal readonly HashSet<AuditRow> Deductions = new HashSet<AuditRow>();
        }

        internal Rating Rate()
        {
            var result = new Rating();
            var warnings = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var group in new[] { Machine, Persistent })
            {
                foreach (var row in group)
                {
                    if (row == null || string.IsNullOrWhiteSpace(row.Name) || string.IsNullOrWhiteSpace(row.Value)
                        || (row.Evidence != SystemAudit.EvMeasuredLocal && row.Evidence != SystemAudit.EvMeasuredControlled
                            && row.Evidence != SystemAudit.EvMechanism))
                    {
                        result.Skipped++;
                        continue;
                    }
                    result.Checked++;
                    if (!row.Warn) continue;
                    string id = string.IsNullOrEmpty(row.FixKey) ? "item/" + row.Name.Trim() : "fix/" + row.FixKey;
                    if (warnings.Add(id)) result.Deductions.Add(row);
                }
            }
            if (MeasureOk && MeasureWindowMs > 0 && CpuBusy >= 0 && CpuBusy <= 1 && !MissingCoreReadings
                && Machine.Count != 0 && Persistent.Count != 0 && result.Skipped == 0)
                result.Score = Math.Max(0, 100 - result.Deductions.Count * PointsPerWarning);
            return result;
        }
    }
}
