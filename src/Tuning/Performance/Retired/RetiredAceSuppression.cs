using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    internal sealed class RetiredAceSuppression : RetiredAction
    {
        internal const string ReceiptKey = "AceSuppressionLedgerV1";

        private const string Header = "ace1";
        private const int EcoQos = 1;
        private const int FullAccess = 0x3200;
        private const int BasicAccess = 0x1200;
        private const int MaxRows = 64;

        internal static readonly RetiredAceSuppression Instance = new RetiredAceSuppression();

        private RetiredAceSuppression() : base("GmAceSuppressV1", "ACE 压制", "ACE suppression") { }

        internal override bool HasOwnRecord
        {
            get
            {
                string raw;
                return !Settings.TryLoadStr(ReceiptKey, out raw) || !string.IsNullOrEmpty(raw);
            }
        }

        internal override bool AcceptsTarget(string target)
        {
            return false;
        }

        internal override string Read(string target)
        {
            throw new NotSupportedException("the ACE receipt is restored as a whole");
        }

        internal override bool Write(string target, string value)
        {
            throw new NotSupportedException("the ACE receipt is restored as a whole");
        }

        internal override bool DiscardOwnRecord()
        {
            return Settings.SaveStrDurable(ReceiptKey, "");
        }

        internal override RetiredActionRestore.Outcome RestoreOwnRecord(out string reason)
        {
            reason = null;
            string raw;
            if (!Settings.TryLoadStr(ReceiptKey, out raw))
            {
                reason = Logger.Text("回执暂时读不到", "receipt could not be read");
                return RetiredActionRestore.Outcome.Pending;
            }
            List<Row> rows;
            if (!Parse(raw, out rows))
            {
                reason = Logger.Text("回执格式无效 只清记录", "receipt is invalid; record cleared");
                return DiscardOwnRecord() ? RetiredActionRestore.Outcome.RecordCleared : RetiredActionRestore.Outcome.Pending;
            }
            bool wrote = false;
            var kept = new List<Row>();
            foreach (Row row in rows)
            {
                bool settled;
                try { settled = Restore(row, ref wrote); }
                catch { settled = false; }
                if (!settled) kept.Add(row);
            }
            if (!Settings.SaveStrDurable(ReceiptKey, Encode(kept)))
            {
                reason = Logger.Text("回执未能清除", "receipt could not be cleared");
                return RetiredActionRestore.Outcome.Pending;
            }
            if (kept.Count > 0)
            {
                reason = Logger.Text("部分进程未能恢复", "some processes could not be restored");
                return RetiredActionRestore.Outcome.Pending;
            }
            return wrote ? RetiredActionRestore.Outcome.Restored : RetiredActionRestore.Outcome.AlreadyOriginal;
        }

        private sealed class Row
        {
            internal int Pid;
            internal long Creation;
            internal string Path;
            internal long PriorityOriginal = -1, PriorityApplied = -1;
            internal long IoOriginal = -1, IoApplied = -1;
            internal long PageOriginal = -1, PageApplied = -1;
            internal int QosOriginalControl, QosOriginalState;
            internal bool QosApplied;
            internal ulong AffinityOriginal, AffinityApplied;

            internal bool Empty
            {
                get { return PriorityApplied < 0 && IoApplied < 0 && PageApplied < 0 && !QosApplied && AffinityApplied == 0; }
            }
        }

        private enum Identity { Same, Gone, Unknown }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessAffinityMask(IntPtr handle, out UIntPtr process, out UIntPtr system);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessGroupAffinity(IntPtr handle, ref ushort count, [Out] ushort[] groups);

        private static IntPtr Open(int pid, out int error)
        {
            Native.TryEnableDebugPrivilege();
            IntPtr handle = Native.OpenProcess(FullAccess, false, pid);
            error = handle == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            if (handle == IntPtr.Zero && error != 87)
            {
                handle = Native.OpenProcess(BasicAccess, false, pid);
                error = handle == IntPtr.Zero ? Marshal.GetLastWin32Error() : 0;
            }
            return handle;
        }

        private static Identity Check(Row row)
        {
            Native.TryEnableDebugPrivilege();
            IntPtr handle = Native.OpenProcess(0x1000, false, row.Pid);
            if (handle == IntPtr.Zero) return Marshal.GetLastWin32Error() == 87 ? Identity.Gone : Identity.Unknown;
            try
            {
                int state = Native.QueryProcessIdentityState(handle, row.Creation);
                return state == 0 ? Identity.Same : state == 1 ? Identity.Gone : Identity.Unknown;
            }
            finally { Native.CloseHandle(handle); }
        }

        private static bool TryReadAffinity(IntPtr handle, out ulong mask, out ulong system)
        {
            mask = 0; system = 0;
            ushort count = 4;
            ushort[] groups = new ushort[count];
            if (!GetProcessGroupAffinity(handle, ref count, groups) || count != 1) return false;
            UIntPtr process, all;
            if (!GetProcessAffinityMask(handle, out process, out all) || process == UIntPtr.Zero || all == UIntPtr.Zero) return false;
            mask = process.ToUInt64(); system = all.ToUInt64();
            return true;
        }

        private static bool Restore(Row row, ref bool wrote)
        {
            int error;
            IntPtr handle = Open(row.Pid, out error);
            if (handle == IntPtr.Zero) return error == 87 || Check(row) == Identity.Gone;
            try
            {
                int identity = Native.QueryProcessIdentityState(handle, row.Creation);
                if (identity == 1) return true;
                if (identity != 0) return false;
                bool settled = true;
                if (row.PriorityApplied >= 0)
                {
                    uint current = Native.GetPriorityClass(handle);
                    if (current == 0) settled = false;
                    else if (current != row.PriorityApplied) row.PriorityApplied = -1;
                    else if (Native.SetPriorityClass(handle, (uint)row.PriorityOriginal) && Native.GetPriorityClass(handle) == row.PriorityOriginal) { row.PriorityApplied = -1; wrote = true; }
                    else settled = false;
                }
                if (row.AffinityApplied != 0)
                {
                    ulong current, system;
                    if (!TryReadAffinity(handle, out current, out system)) settled = false;
                    else if (current != row.AffinityApplied) row.AffinityApplied = 0;
                    else if ((row.AffinityOriginal & ~system) == 0 && Native.SetProcessAffinityMask(handle, new UIntPtr(row.AffinityOriginal)) && Native.QueryAffinity(handle) == row.AffinityOriginal) { row.AffinityApplied = 0; wrote = true; }
                    else settled = false;
                }
                if (row.IoApplied >= 0)
                {
                    int current = Native.QueryIoPriority(handle);
                    if (current < 0) settled = false;
                    else if (current != row.IoApplied) row.IoApplied = -1;
                    else if (Native.TrySetIoPriority(handle, (int)row.IoOriginal) && Native.QueryIoPriority(handle) == row.IoOriginal) { row.IoApplied = -1; wrote = true; }
                    else settled = false;
                }
                if (row.PageApplied >= 0)
                {
                    int current = Native.QueryPagePriority(handle);
                    if (current < 0) settled = false;
                    else if (current != row.PageApplied) row.PageApplied = -1;
                    else if (Native.TrySetPagePriority(handle, (int)row.PageOriginal) && Native.QueryPagePriority(handle) == row.PageOriginal) { row.PageApplied = -1; wrote = true; }
                    else settled = false;
                }
                if (row.QosApplied)
                {
                    int control, state;
                    if (!Native.TryQueryPowerThrottling(handle, out control, out state) || control < 0 || state < 0) settled = false;
                    else if ((control & EcoQos) == 0 || (state & EcoQos) == 0) row.QosApplied = false;
                    else
                    {
                        int targetControl = (control & ~EcoQos) | row.QosOriginalControl;
                        int targetState = (state & ~EcoQos) | row.QosOriginalState;
                        if (Native.RestorePowerThrottling(handle, targetControl, targetState)) { row.QosApplied = false; wrote = true; }
                        else settled = false;
                    }
                }
                return settled && row.Empty;
            }
            finally { Native.CloseHandle(handle); }
        }

        private static string Encode(List<Row> rows)
        {
            if (rows.Count == 0) return "";
            var text = new StringBuilder(Header).Append('\n');
            foreach (Row row in rows)
            {
                text.Append(row.Pid.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.Creation.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(row.Path ?? ""))).Append('|')
                    .Append(row.PriorityOriginal.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.PriorityApplied.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.IoOriginal.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.IoApplied.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.PageOriginal.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.PageApplied.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.QosOriginalControl.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.QosOriginalState.ToString(CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.QosApplied ? '1' : '0').Append('|')
                    .Append(row.AffinityOriginal.ToString("X", CultureInfo.InvariantCulture)).Append('|')
                    .Append(row.AffinityApplied.ToString("X", CultureInfo.InvariantCulture)).Append('\n');
            }
            return text.ToString();
        }

        private static bool Parse(string raw, out List<Row> rows)
        {
            rows = new List<Row>();
            if (raw == null) return false;
            if (raw.Length == 0) return true;
            try
            {
                string[] lines = raw.Split('\n');
                if (lines.Length < 2 || lines.Length > MaxRows + 2 || lines[0] != Header) return false;
                for (int i = 1; i < lines.Length; i++)
                {
                    if (lines[i].Length == 0) continue;
                    string[] p = lines[i].Split('|');
                    if (p.Length != 14) return false;
                    var row = new Row
                    {
                        Pid = int.Parse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        Creation = long.Parse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        Path = Encoding.UTF8.GetString(Convert.FromBase64String(p[2])),
                        PriorityOriginal = long.Parse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        PriorityApplied = long.Parse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        IoOriginal = long.Parse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        IoApplied = long.Parse(p[6], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        PageOriginal = long.Parse(p[7], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        PageApplied = long.Parse(p[8], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        QosOriginalControl = int.Parse(p[9], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        QosOriginalState = int.Parse(p[10], NumberStyles.Integer, CultureInfo.InvariantCulture),
                        QosApplied = p[11] == "1",
                        AffinityOriginal = ulong.Parse(p[12], NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                        AffinityApplied = ulong.Parse(p[13], NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                    };
                    if (row.Pid <= 0 || row.Creation <= 0 || (p[11] != "0" && p[11] != "1")
                        || (row.PriorityApplied >= 0 && row.PriorityOriginal <= 0)
                        || (row.IoApplied >= 0 && row.IoOriginal < 0) || (row.PageApplied >= 0 && row.PageOriginal < 0)
                        || (row.AffinityApplied != 0 && row.AffinityOriginal == 0)
                        || (row.QosOriginalControl & ~EcoQos) != 0 || (row.QosOriginalState & ~EcoQos) != 0) return false;
                    rows.Add(row);
                }
                return true;
            }
            catch { return false; }
        }
    }
}
