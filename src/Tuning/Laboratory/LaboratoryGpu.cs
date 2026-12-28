using System;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    // 仅恢复旧版本留下的 GPU 回执。对局和预设不再接管显卡功耗或频率。
    internal static class LaboratoryGpu
    {
        internal const string PowerKey = "LabGpuPowerMaxV1";
        internal const string ClockKey = "LabGpuClockMaxV1";
        internal const string PowerReceipt = "LabGpuPowerReceiptV1";
        internal const string ClockReceipt = "LabGpuClockReceiptV1";
        private static readonly object sync = new object();
        private sealed class Control
        {
            internal string Key, Receipt, Zh = "关闭", En = "Off";
            internal bool RecoveryPending;
            internal LaboratoryFailureBudget Failures = new LaboratoryFailureBudget();
        }
        private static readonly Control power = new Control { Key = PowerKey, Receipt = PowerReceipt };
        private static readonly Control clock = new Control { Key = ClockKey, Receipt = ClockReceipt };
        private static long session;
        internal static void BeginAutomaticCycle(long value)
        {
            lock (sync)
            {
                if (value <= session) return;
                session = value;
                foreach (Control c in new[] { power, clock }) c.Failures.BeginSession(value);
            }
        }
        internal static bool HasResidue
        {
            get
            {
                lock (sync)
                {
                    string a, b;
                    return !Load(PowerReceipt, out a) || !Load(ClockReceipt, out b) || a.Length > 0 || b.Length > 0;
                }
            }
        }
        internal sealed class Sample
        {
            internal string Vendor, Id;
            internal long Current, Maximum, Minimum, Context;
        }
        private sealed class Receipt
        {
            internal Sample Device;
            internal long Original, Applied;
        }
        private static void Status(Control c, string zh, string en) { c.Zh = zh; c.En = en; }
        internal static string State(string key)
        {
            lock (sync)
            {
                Control c = key == PowerKey ? power : key == ClockKey ? clock : null;
                return c == null ? "" : PerformancePolicy.Text(c.Zh, c.En);
            }
        }
        internal static bool Restore()
        {
            lock (sync)
            {
                bool a = RestoreOne(power), b = RestoreOne(clock);
                return a & b;
            }
        }
        internal static bool Restore(long expectedSession)
        { lock (sync) return expectedSession == session && Restore(); }
        // 用户在超频页主动应用时调用 每次都真正重试 不受自动恢复的退避和次数限制 也不消耗它的预算
        internal static bool RestoreManually()
        {
            lock (sync)
            {
                bool a = RestoreManually(power), b = RestoreManually(clock);
                return a & b;
            }
        }
        private static bool RestoreManually(Control c)
        {
            bool ok = false;
            try { ok = RestoreOneCore(c); return ok; }
            finally
            {
                c.RecoveryPending = !ok;
                if (ok) c.Failures.Neutral("restore");
                else Logger.Warn(Logger.Format("旧版显卡设置手动恢复未完成 {0}：{1}", "Manual restore of previous GPU setting incomplete {0}: {1}", c.Key, c.Zh + " / " + c.En));
            }
        }
        // 未结清的旧版设置及其原因 供界面说明为什么不能应用
        internal static string PendingDetail
        {
            get
            {
                lock (sync)
                {
                    var parts = new System.Collections.Generic.List<string>();
                    foreach (Control c in new[] { power, clock })
                    {
                        string raw;
                        if (Load(c.Receipt, out raw) && raw.Length == 0) continue;
                        string name = c == power ? PerformancePolicy.Text("功耗上限", "power limit") : PerformancePolicy.Text("锁频", "clock lock");
                        parts.Add(name + PerformancePolicy.Text("：", ": ") + PerformancePolicy.Text(c.Zh, c.En));
                    }
                    return string.Join(PerformancePolicy.Text("；", "; "), parts.ToArray());
                }
            }
        }
        // 用户确认后放弃永远恢复不了的旧记录 不写显卡 原始记录写进日志备查
        internal static bool Abandon()
        {
            lock (sync)
            {
                bool ok = true;
                foreach (Control c in new[] { power, clock })
                {
                    string raw;
                    bool readable = Load(c.Receipt, out raw);
                    if (readable && raw.Length == 0) continue;
                    Logger.Warn(Logger.Format("用户放弃旧版显卡恢复记录 {0}={1}", "User abandoned the previous GPU restore record {0}={1}", c.Receipt, readable ? raw : "(unreadable)"));
                    if (!Save(c.Receipt, "")) { ok = false; continue; }
                    c.RecoveryPending = false;
                    c.Failures.Neutral("restore");
                    Status(c, "关闭", "Off");
                }
                return ok;
            }
        }
        internal static bool RecoveryExhausted
        { get { lock (sync) return (!power.RecoveryPending || power.Failures.Exhausted("restore", 3))
            && (!clock.RecoveryPending || clock.Failures.Exhausted("restore", 3)); } }
        private static DateTime Now
        {
            get
            {
#if PAVISE_LAB_GPU_CHECKS
                if (NowForTest == null) throw new InvalidOperationException("Unmocked laboratory GPU clock");
                return NowForTest();
#else
                return DateTime.UtcNow;
#endif
            }
        }
        private static bool Load(string key, out string value)
        {
#if PAVISE_LAB_GPU_CHECKS
            if (LoadForTest == null) throw new InvalidOperationException("Unmocked GPU receipt read");
            value = LoadForTest(key); return value != null;
#else
            return Settings.TryLoadStr(key, out value);
#endif
        }
        private static bool Save(string key, string value)
        {
#if PAVISE_LAB_GPU_CHECKS
            if (SaveForTest == null) throw new InvalidOperationException("Unmocked GPU receipt write");
            if (!SaveForTest(key, value)) return false;
#else
            if (!Settings.SaveStrDurable(key, value)) return false;
#endif
            string check;
            return Load(key, out check) && check == value;
        }
        private static bool ValidLimits(string key, string vendor, long original, long applied)
        {
            if (original > applied) return false;
            // AMD 功耗使用驱动给出的有符号百分比
            if (key == PowerKey && vendor == "amd") return original >= int.MinValue && applied <= int.MaxValue;
            return applied > 0;
        }
        private static bool Decode(string key, string raw, out Receipt r)
        {
            r = null;
            try
            {
                string[] p = raw.Split(';');
                long original, applied, context;
                if (p.Length != 6 || p[0] != "1" || (p[1] != "nv" && p[1] != "amd")
                    || !long.TryParse(p[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out original)
                    || !long.TryParse(p[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out applied)
                    || !long.TryParse(p[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out context)) return false;
                string id = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(p[2]));
                if (id.Length == 0 || id.Length > 1024 || !ValidLimits(key, p[1], original, applied)) return false;
                r = new Receipt { Device = new Sample { Vendor = p[1], Id = id, Context = context }, Original = original, Applied = applied };
                return true;
            }
            catch { return false; }
        }
        private static bool RestoreOne(Control c)
        {
            if (!c.Failures.CanAttempt("restore", Now.Ticks, 3)) { c.Failures.ReportRecovery("restore", 3); return false; }
            bool ok = false;
            try { ok = RestoreOneCore(c); return ok; }
            finally
            {
                c.RecoveryPending = !ok;
                if (ok) c.Failures.Neutral("restore");
                else { c.Failures.Failed("restore", Now.Ticks, 3, c.Key); c.Failures.ReportRecovery("restore", 3); }
            }
        }
        private static bool RestoreOneCore(Control c)
        {
            string raw;
            if (!Load(c.Receipt, out raw)) { Status(c, "无法读取恢复记录", "Recovery record is unreadable"); return false; }
            if (raw.Length == 0) { Status(c, "关闭", "Off"); return true; }
            Receipt r;
            if (!Decode(c.Key, raw, out r)) { Status(c, "恢复记录损坏，保留待处理", "Invalid recovery record retained"); return false; }
            bool valid = c.Key == ClockKey
                ? r.Device.Vendor == "nv" ? r.Original == -1 && r.Device.Context == 0
                    : r.Original > 0 && r.Device.Context == r.Applied
                : r.Device.Context == 0 && (r.Device.Vendor != "nv" || r.Original > 0);
            if (!valid) { Status(c, "恢复记录与功能不匹配，保留待处理", "Recovery record does not match feature; retained"); return false; }
            // Never let a stale legacy receipt undo an overlapping OC profile.
            if (GpuOverclock.OwnsLegacySetting(c.Key == PowerKey))
            {
                Status(c, "显卡超频恢复记录尚未结清", "Overclock recovery pending");
                return false;
            }
            if (c.Key == ClockKey && r.Device.Vendor == "nv")
            {
                // 显式接管约定 NVML 不能读取原先锁频范围 重置只能回到驱动自动频率 不能编造原值

                if (!ResetNvClock(r.Device)) { Status(c, "恢复自动调频失败，保留恢复记录", "Automatic-clock reset failed; record retained"); return false; }
            }
            else
            {
                Sample current; string reason;
                if (!Probe(c.Key, r.Device, out current, out reason))
                { Status(c, "设备不可读，保留恢复记录", "Device unreadable; recovery record retained"); return false; }
                if (current.Current == r.Applied && current.Context == r.Device.Context)
                {
                    if (!Write(c.Key, current, r.Original)) { Status(c, "恢复失败，保留恢复记录", "Restore failed; record retained"); return false; }
                    Sample check;
                    if (!Probe(c.Key, r.Device, out check, out reason) || check.Current != r.Original || check.Context != r.Device.Context)
                    { Status(c, "恢复尚未核验，保留恢复记录", "Restore not verified; record retained"); return false; }
                }
                // 其他写入方已改设置时 直接让出所有权 不再写入
            }
            if (!Save(c.Receipt, "")) { Status(c, "设置已恢复，记录清理待重试", "Setting restored; record cleanup pending"); return false; }
            Status(c, "关闭", "Off"); return true;
        }
        private static bool Probe(string key, Sample wanted, out Sample sample, out string reason)
        {
#if PAVISE_LAB_GPU_CHECKS
            if (ProbeForTest == null) throw new InvalidOperationException("Unmocked GPU probe");
            return ProbeForTest(key, wanted, out sample, out reason);
#else
            sample = null; reason = PerformancePolicy.Text("未找到唯一独立显卡", "No unique discrete GPU");
            string vendor = wanted.Vendor;
            if (vendor == "nv") return Nvml.Read(key, wanted, out sample, out reason);
            if (vendor == "amd") return AmdRead(key, wanted, out sample, out reason);
            reason = PerformancePolicy.Text("显卡厂商不支持", "GPU vendor is unsupported"); return false;
#endif
        }
        private static bool Write(string key, Sample device, long value)
        {
#if PAVISE_LAB_GPU_CHECKS
            if (WriteForTest == null) throw new InvalidOperationException("Unmocked GPU write");
            return WriteForTest(key, device, value);
#else
            if (device.Vendor == "nv") return Nvml.Write(key, device, value);
            return AmdWrite(key, device, value);
#endif
        }
        private static bool ResetNvClock(Sample device)
        {
#if PAVISE_LAB_GPU_CHECKS
            if (ResetClockForTest == null) throw new InvalidOperationException("Unmocked GPU clock reset");
            return ResetClockForTest(device);
#else
            return Nvml.Reset(device);
#endif
        }
        internal static bool AmdClockMaximumIsAbsolute(string architecture)
        {
            if (string.IsNullOrEmpty(architecture)) return false;
            string name = architecture.Trim().ToUpperInvariant().Replace(" ", "").Replace("™", "").Replace("(TM)", "");
            if (name.StartsWith("AMD", StringComparison.Ordinal)) name = name.Substring(3);
            switch (name)
            {
                case "RDNA1": case "RDNA1.0":
                case "RDNA2": case "RDNA2.0":
                case "RDNA3": case "RDNA3.0": case "RDNA3.5":
                case "GFX10": case "GFX10.1": case "GFX10.2": case "GFX10.3":
                case "GFX11": case "GFX11.0": case "GFX11.5":
                    return true;
                default:
                    return false;
            }
        }

        internal static bool ReadAmdClock(IntPtr gpu, string id, out Sample sample, out string reason)
        {
            sample = null;
            // 旧版回执按记录的频率核对，只允许恢复原下限。
            bool supported;
            int current, maximum;
            AdlxIntRange range;
            if (!AdlxApi.GfxMinGet(gpu, out supported, out current, out maximum, out range) || !supported)
            {
                reason = PerformancePolicy.Text("AMD 驱动无法提供核心频率范围", "AMD driver clock range is unavailable");
                return false;
            }
            sample = new Sample { Vendor = "amd", Id = id, Current = current, Maximum = maximum, Minimum = range.Min, Context = maximum };
            reason = "";
            return true;
        }

        private static bool AmdRead(string key, Sample wanted, out Sample sample, out string reason)
        {
            sample = null; reason = PerformancePolicy.Text("AMD 驱动接口不支持或无法读取", "AMD driver API is unsupported or unreadable");
            if (!AdlxApi.Available) return false;
            IntPtr[] devices = AdlxApi.GetGpus();
            if (devices == null) return false;
            try
            {
                IntPtr found = IntPtr.Zero; string id = null;
                foreach (IntPtr gpu in devices)
                {
                    string pnp = AdlxApi.GpuPnpString(gpu);
                    if (!string.Equals(wanted.Id, pnp, StringComparison.OrdinalIgnoreCase)) continue;
                    if (found != IntPtr.Zero) { reason = PerformancePolicy.Text("AMD 目标设备不唯一", "AMD target device is ambiguous"); return false; }
                    found = gpu; id = pnp;
                }
                if (found == IntPtr.Zero || string.IsNullOrEmpty(id)) return false;
                bool supported; int current, maximum;
                if (key == PowerKey)
                {
                    if (!AdlxApi.PowerLimitGet(found, out supported, out current, out maximum) || !supported) return false;
                    sample = new Sample { Vendor = "amd", Id = id, Current = current, Maximum = maximum };
                }
                else return ReadAmdClock(found, id, out sample, out reason);
                return true;
            }
            catch { return false; }
            finally { AdlxApi.ReleaseAll(devices); }
        }
        private static bool AmdWrite(string key, Sample device, long value)
        {
            if (value < int.MinValue || value > int.MaxValue || !AdlxApi.Available) return false;
            IntPtr[] devices = AdlxApi.GetGpus();
            if (devices == null) return false;
            try
            {
                IntPtr found = IntPtr.Zero;
                foreach (IntPtr gpu in devices)
                {
                    if (!string.Equals(AdlxApi.GpuPnpString(gpu), device.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    if (found != IntPtr.Zero) return false;
                    found = gpu;
                }
                if (found == IntPtr.Zero) return false;
                bool supported; int current, maximum;
                if (key == PowerKey)
                {
                    return AdlxApi.PowerLimitSet(found, device.Current, device.Maximum, (int)value);
                }
                AdlxIntRange range;
                if (!AdlxApi.GfxMinGet(found, out supported, out current, out maximum, out range) || !supported
                    || current != device.Current || maximum != device.Context || value <= 0 || !range.Contains(value)) return false;
                return AdlxApi.GfxMinSet(found, (int)value);
            }
            catch { return false; }
            finally { AdlxApi.ReleaseAll(devices); }
        }
        private static class Nvml
        {
            [DllImport("nvml.dll", EntryPoint = "nvmlInit_v2")] private static extern int Init();
            [DllImport("nvml.dll", EntryPoint = "nvmlShutdown")] private static extern int Shutdown();
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetHandleByUUID", CharSet = CharSet.Ansi)] private static extern int ByUuid(string uuid, out IntPtr gpu);
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetUUID", CharSet = CharSet.Ansi)] private static extern int Uuid(IntPtr gpu, StringBuilder uuid, uint length);
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerManagementLimit")] private static extern int Power(IntPtr gpu, out uint value);
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceGetPowerManagementLimitConstraints")] private static extern int PowerRange(IntPtr gpu, out uint min, out uint max);
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceSetPowerManagementLimit")] private static extern int SetPower(IntPtr gpu, uint value);
            [DllImport("nvml.dll", EntryPoint = "nvmlDeviceResetGpuLockedClocks")] private static extern int ResetClock(IntPtr gpu);
            private static bool Handle(Sample wanted, out IntPtr gpu, out string id)
            {
                gpu = IntPtr.Zero; id = null;
                if (ByUuid(wanted.Id, out gpu) != 0) return false;
                var buffer = new StringBuilder(96);
                if (Uuid(gpu, buffer, (uint)buffer.Capacity) != 0) return false;
                id = buffer.ToString();
                return id.StartsWith("GPU-", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(wanted.Id, id, StringComparison.OrdinalIgnoreCase);
            }
            internal static bool Read(string key, Sample wanted, out Sample sample, out string reason)
            {
                sample = null; reason = PerformancePolicy.Text("NVIDIA 驱动接口不支持、设备不唯一或无法读取", "NVIDIA API unsupported, target ambiguous, or unreadable");
                bool opened = false;
                try
                {
                    if (Init() != 0) return false;
                    opened = true; IntPtr gpu; string id;
                    if (!Handle(wanted, out gpu, out id)) return false;
                    uint current, minimum, maximum;
                    if (key != PowerKey || Power(gpu, out current) != 0 || PowerRange(gpu, out minimum, out maximum) != 0
                        || current < minimum || current > maximum) return false;
                    sample = new Sample { Vendor = "nv", Id = id, Current = current, Minimum = minimum, Maximum = maximum };
                    return true;
                }
                catch { return false; }
                finally { if (opened) try { Shutdown(); } catch { } }
            }
            internal static bool Write(string key, Sample device, long value)
            {
                bool opened = false;
                try
                {
                    if (value <= 0 || value > uint.MaxValue || Init() != 0) return false;
                    opened = true; IntPtr gpu; string id;
                    if (!Handle(device, out gpu, out id)) return false;
                    if (key != PowerKey) return false;
                    uint minimum, maximum, current;
                    if (PowerRange(gpu, out minimum, out maximum) != 0 || value < minimum || value > maximum
                        || Power(gpu, out current) != 0 || current != device.Current) return false;
                    return SetPower(gpu, (uint)value) == 0;
                }
                catch { return false; }
                finally { if (opened) try { Shutdown(); } catch { } }
            }
            internal static bool Reset(Sample device)
            {
                bool opened = false;
                try
                {
                    if (Init() != 0) return false;
                    opened = true; IntPtr gpu; string id;
                    return Handle(device, out gpu, out id) && ResetClock(gpu) == 0;
                }
                catch { return false; }
                finally { if (opened) try { Shutdown(); } catch { } }
            }
        }
#if PAVISE_LAB_GPU_CHECKS
        internal delegate bool ProbeDelegate(string key, Sample wanted, out Sample sample, out string reason);
        internal static ProbeDelegate ProbeForTest;
        internal static Func<string, Sample, long, bool> WriteForTest;
        internal static Func<Sample, bool> ResetClockForTest;
        internal static Func<string, string> LoadForTest;
        internal static Func<string, string, bool> SaveForTest;
        internal static Func<DateTime> NowForTest;
        internal static void ResetForTest()
        {
            session = 0;
            foreach (Control c in new[] { power, clock })
            { c.Failures = new LaboratoryFailureBudget(); c.RecoveryPending = false; Status(c, "关闭", "Off"); }
        }
#endif
    }
}
