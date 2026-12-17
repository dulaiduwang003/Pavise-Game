using System;
using System.Globalization;
using System.Text;

namespace PaviseApp
{
    internal sealed class GpuOcReceipt
    {
        internal sealed class Item
        {
            internal long Original, Applied;
            // Between writing the intent and verifying the driver, either value can be live.
            internal long? Previous;

            internal Item(long original, long applied) { Original = original; Applied = applied; }

            internal static Item Stage(Item old, long current, long target)
            {
                if (old == null) return new Item(current, target);
                // A competing value is never ours to undo. Priority mode keeps the
                // original baseline but must not claim the competing value as Previous.
                if (!old.Owns(current)) return new Item(old.Original, target);
                var next = new Item(old.Original, target);
                if (current != target && current != old.Original) next.Previous = current;
                return next;
            }

            internal bool Owns(long value) { return value == Applied || value == Previous; }
        }

        internal GpuOcVendor Vendor;
        internal string DeviceId = "";
        internal Item Core, Mem, Power, Temp, Voltage, MinimumCore;
        internal int[] CurveOriginal, CurveApplied, CurvePrevious;
        internal int[] NativeFanOriginal, NativeFanApplied, NativeFanPrevious;
        internal bool LockApplied;
        internal bool FansTouched;
        internal bool[] FanManual = new bool[0];
        internal int[] FanTarget = new int[0];

        internal bool Matches(GpuOcCaps caps)
        {
            return caps != null && Vendor == caps.Vendor && string.Equals(DeviceId, caps.DeviceId, StringComparison.OrdinalIgnoreCase);
        }

        internal bool IsEmpty
        {
            get { return Core == null && Mem == null && Power == null && Temp == null && Voltage == null && CurveOriginal == null && MinimumCore == null && !LockApplied && !FansTouched; }
        }

        internal bool CommitTargets()
        {
            bool changed = CurvePrevious != null || NativeFanPrevious != null;
            CurvePrevious = NativeFanPrevious = null;
            foreach (Item item in new[] { Core, Mem, Power, Temp, Voltage, MinimumCore })
                if (item != null && item.Previous.HasValue) { item.Previous = null; changed = true; }
            return changed;
        }

        internal void ForgetFanTargets()
        {
            FansTouched = false;
            NativeFanApplied = NativeFanOriginal = NativeFanPrevious = null;
        }

        private static string I(Item item)
        {
            return item == null ? "" : item.Original.ToString(CultureInfo.InvariantCulture) + "/" + item.Applied.ToString(CultureInfo.InvariantCulture)
                + (item.Previous.HasValue ? "/" + item.Previous.Value.ToString(CultureInfo.InvariantCulture) : "");
        }

        private static bool TryI(string raw, out Item item, bool allowPrevious = false)
        {
            item = null;
            if (raw.Length == 0) return true;
            string[] pair = raw.Split('/');
            long original, applied;
            if ((pair.Length != 2 && !(allowPrevious && pair.Length == 3)) || !long.TryParse(pair[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out original)
                || !long.TryParse(pair[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out applied)) return false;
            item = new Item(original, applied);
            if (pair.Length == 3)
            {
                long previous;
                if (!long.TryParse(pair[2], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out previous)) return false;
                item.Previous = previous;
            }
            return true;
        }

        private static string Ints(int[] values)
        {
            if (values == null) return "";
            var text = new StringBuilder("c");
            for (int i = 0; i < values.Length; i++) text.Append(i == 0 ? "" : ",").Append(values[i].ToString(CultureInfo.InvariantCulture));
            return text.ToString();
        }

        private static bool TryInts(string raw, out int[] values)
        {
            values = null;
            if (raw.Length == 0) return true;
            if (raw[0] != 'c') return false;
            string body = raw.Substring(1);
            if (body.Length == 0) { values = new int[0]; return true; }
            string[] parts = body.Split(',');
            if (parts.Length > 255) return false;
            var result = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!int.TryParse(parts[i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result[i])) return false;
            values = result;
            return true;
        }

        internal string Encode()
        {
            var fans = new StringBuilder();
            if (FansTouched)
            {
                fans.Append('F');
                for (int i = 0; i < FanManual.Length; i++)
                    fans.Append(i == 0 ? "" : ",").Append(FanManual[i] ? "m" : "a").Append(FanTarget[i].ToString(CultureInfo.InvariantCulture));
            }
            return "v3;" + ((int)Vendor).ToString(CultureInfo.InvariantCulture) + ";" + Convert.ToBase64String(Encoding.UTF8.GetBytes(DeviceId ?? ""))
                + ";" + I(Core) + ";" + I(Mem) + ";" + I(Power) + ";" + I(Temp) + ";" + (LockApplied ? "1" : "0") + ";" + fans
                + ";" + I(Voltage) + ";" + Ints(CurveOriginal) + ";" + Ints(CurveApplied)
                + ";" + I(MinimumCore) + ";" + Ints(CurvePrevious)
                + ";" + Ints(NativeFanOriginal) + ";" + Ints(NativeFanApplied) + ";" + Ints(NativeFanPrevious);
        }

        internal static bool TryDecode(string raw, out GpuOcReceipt receipt)
        {
            receipt = null;
            try
            {
                string[] p = (raw ?? "").Split(';');
                int vendor;
                bool v3 = p.Length == 17 && p[0] == "v3";
                bool v2 = p.Length == 12 && p[0] == "v2";
                if (!(v3 || v2 || p.Length == 9 && p[0] == "v1") || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out vendor)
                    || vendor < (int)GpuOcVendor.Nvidia || vendor > (int)GpuOcVendor.Amd || (p[7] != "0" && p[7] != "1")) return false;
                var r = new GpuOcReceipt { Vendor = (GpuOcVendor)vendor, DeviceId = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(p[2])), LockApplied = p[7] == "1" };
                if (r.DeviceId.Length == 0 || r.DeviceId.Length > 512) return false;
                if (!TryI(p[3], out r.Core, v3) || !TryI(p[4], out r.Mem, v3) || !TryI(p[5], out r.Power, v3) || !TryI(p[6], out r.Temp, v3)) return false;
                if (v2 || v3)
                {
                    if (!TryI(p[9], out r.Voltage, v3) || !TryInts(p[10], out r.CurveOriginal) || !TryInts(p[11], out r.CurveApplied)) return false;
                    if ((r.CurveOriginal == null) != (r.CurveApplied == null)
                        || r.CurveOriginal != null && r.CurveOriginal.Length != r.CurveApplied.Length) return false;
                }
                if (v3)
                {
                    if (!TryI(p[12], out r.MinimumCore, true) || !TryInts(p[13], out r.CurvePrevious)
                        || !TryInts(p[14], out r.NativeFanOriginal) || !TryInts(p[15], out r.NativeFanApplied)
                        || !TryInts(p[16], out r.NativeFanPrevious)) return false;
                    if (r.MinimumCore != null && (!r.LockApplied || r.Vendor != GpuOcVendor.Amd)
                        || r.CurvePrevious != null && (r.CurveApplied == null || r.CurvePrevious.Length != r.CurveApplied.Length)) return false;
                    if (r.NativeFanOriginal != null || r.NativeFanApplied != null || r.NativeFanPrevious != null)
                    {
                        if (r.Vendor != GpuOcVendor.Amd || p[8].Length == 0 || r.NativeFanOriginal == null || r.NativeFanApplied == null) return false;
                        int count = r.NativeFanOriginal.Length;
                        if (count < 4 || count > 32 || count % 2 != 0 || count != r.NativeFanApplied.Length
                            || r.NativeFanPrevious != null && count != r.NativeFanPrevious.Length) return false;
                    }
                }
                if (p[8].Length > 0)
                {
                    if (p[8][0] != 'F') return false;
                    string[] fans = p[8].Substring(1).Split(',');
                    if (fans.Length > 8) return false;
                    r.FansTouched = true;
                    r.FanManual = new bool[fans.Length];
                    r.FanTarget = new int[fans.Length];
                    for (int i = 0; i < fans.Length; i++)
                    {
                        int target;
                        if (fans[i].Length < 2 || (fans[i][0] != 'm' && fans[i][0] != 'a')
                            || !int.TryParse(fans[i].Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out target) || target > 100) return false;
                        r.FanManual[i] = fans[i][0] == 'm';
                        r.FanTarget[i] = target;
                    }
                }
                receipt = r;
                return true;
            }
            catch (FormatException) { return false; }
            catch (ArgumentException) { return false; }
        }
    }
}
