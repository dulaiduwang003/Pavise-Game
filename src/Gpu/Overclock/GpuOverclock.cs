using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Threading;

namespace PaviseApp
{
    internal static class GpuOverclock
    {
        internal const string ReceiptKey = "GpuOcReceiptV1";
        internal const string ActiveKey = "GpuOcActiveV1";
        internal const string StartupKey = "GpuOcStartupV1";
        internal const string CurrentKey = "GpuOcCurrentV1";
        internal const string SlotKey = "GpuOcSlotV1";
        internal const string SuspendKey = "GpuOcSuspendV1";
        internal const string SlotPrefix = "GpuOcProfileV1_";
        internal const int SlotCount = 5;

        private const int VerifyIntervalMs = 30000;
        private const int FanIntervalMs = 2000;
        private const int FanFailureLimit = 3;
        private const int FanHysteresisC = 3;

        private static readonly object sync = new object();
        private static IGpuOcDriver driver;
        private static GpuOcCaps caps;
        private static string probeReason = "";
        private static bool active;
        private static GpuOcProfile applied;
        private static string statusZh = "未启用", statusEn = "Off";
        private static Thread worker;
        private static AutoResetEvent wake;
        private static volatile bool stopping;
        private static long nextVerify, nextFan;
        private static int lastFanSpeed = -1, lastFanTemp = -1;
        private static int[] ownedFanTargets;
        private static int fanFailures;
        private static bool fanReleasePending;
        private static EventLogWatcher resetWatcher;

        internal static event Action Changed;

#if PAVISE_GPU_OC_CHECKS
        internal static IGpuOcDriver DriverForTest;
        internal static Func<long> NowForTest;

        internal static void ResetForTest()
        {
            lock (sync)
            {
                driver = null; caps = null; active = false; applied = null; stopping = false;
                ForgetFans();
                nextVerify = nextFan = 0;
                SetStatus("未启用", "Off");
            }
        }
#endif

        private static long NowMs
        {
            get
            {
#if PAVISE_GPU_OC_CHECKS
                if (NowForTest != null) return NowForTest();
#endif
                return AutoCores.NowTicks / TimeSpan.TicksPerMillisecond;
            }
        }

        private static IGpuOcDriver[] Candidates()
        {
#if PAVISE_GPU_OC_CHECKS
            if (DriverForTest != null) return new[] { DriverForTest };
#endif
            return new IGpuOcDriver[] { new NvmlOcDriver(), new AdlxOcDriver() };
        }

        private static bool EnsureCaps(out string reason)
        {
            reason = "";
            if (caps != null && driver != null) return true;
            string first = null;
            foreach (IGpuOcDriver candidate in Candidates())
            {
                GpuOcCaps found;
                string why;
                bool ok;
                try { ok = candidate.Probe(out found, out why); }
                catch (Exception error) { ok = false; found = null; why = error.GetType().Name; }
                if (ok && found != null && found.Vendor == candidate.Vendor && !string.IsNullOrWhiteSpace(found.DeviceId)
                    && found.DeviceId.Length <= 512) { driver = candidate; caps = found; probeReason = ""; return true; }
                if (first == null) first = why;
            }
            probeReason = reason = first ?? PerformancePolicy.Text("没有找到可超频的显卡", "No GPU that supports overclocking was found");
            return false;
        }

        internal static GpuOcCaps Caps
        {
            get { lock (sync) { string ignored; return EnsureCaps(out ignored) ? caps : null; } }
        }

        internal static string UnavailableReason
        {
            get { lock (sync) { string reason; return EnsureCaps(out reason) ? "" : reason; } }
        }

        internal static bool Active { get { lock (sync) return active; } }

        internal static GpuOcProfile ActiveProfile
        {
            get { lock (sync) return active && applied != null ? applied.Clone() : new GpuOcProfile(); }
        }

        internal static string Status { get { lock (sync) return PerformancePolicy.Text(statusZh, statusEn); } }

        internal static string SuspendReason { get { return Settings.LoadStr(SuspendKey, ""); } }

        internal static bool ApplyAtStartup
        {
            get { return Settings.Load(StartupKey, false); }
            set { Settings.Save(StartupKey, value); }
        }

        internal static int ActiveSlot
        {
            get
            {
                int slot;
                return int.TryParse(Settings.LoadStr(SlotKey, ""), NumberStyles.None, CultureInfo.InvariantCulture, out slot) && slot >= 1 && slot <= SlotCount ? slot : 0;
            }
        }

        private static GpuOcProfile SavedProfile()
        {
            GpuOcProfile profile;
            return GpuOcProfile.TryDecode(Settings.LoadStr(CurrentKey, ""), out profile) ? profile : new GpuOcProfile();
        }

        internal static GpuOcProfile Current
        {
            get
            {
                lock (sync)
                {
                    GpuOcProfile profile = SavedProfile();
                    return profile.Bound && caps != null && !profile.Matches(caps) ? new GpuOcProfile() : profile;
                }
            }
        }

        internal static GpuOcProfile Slot(int slot)
        {
            GpuOcProfile profile;
            if (slot < 1 || slot > SlotCount) return null;
            return GpuOcProfile.TryDecode(Settings.LoadStr(SlotPrefix + slot.ToString(CultureInfo.InvariantCulture), ""), out profile) ? profile : null;
        }

        internal static bool SaveSlot(int slot, GpuOcProfile profile)
        {
            if (slot < 1 || slot > SlotCount || profile == null) return false;
            lock (sync)
            {
                if (stopping || profile.Bound && !profile.Matches(caps)) return false;
                var saved = profile.Clone();
                if (caps != null) saved.BindTo(caps);
                return Settings.SaveStr(SlotPrefix + slot.ToString(CultureInfo.InvariantCulture), saved.Encode())
                    && Settings.SaveStr(SlotKey, slot.ToString(CultureInfo.InvariantCulture));
            }
        }

        internal static bool ClearSlot(int slot)
        {
            if (slot < 1 || slot > SlotCount) return false;
            if (ActiveSlot == slot) Settings.SaveStr(SlotKey, "");
            return Settings.SaveStr(SlotPrefix + slot.ToString(CultureInfo.InvariantCulture), "");
        }

        private static volatile bool claimingPower, claimingLock;

        internal static bool ClaimsPower { get { GpuOcReceipt r; return claimingPower || !LoadReceipt(out r) || r != null && r.Power != null; } }

        internal static bool ClaimsLockedClock { get { GpuOcReceipt r; return claimingLock || !LoadReceipt(out r) || r != null && r.LockApplied; } }

        internal static bool HasResidue { get { GpuOcReceipt r; return !LoadReceipt(out r) || r != null; } }

        private static void SetStatus(string zh, string en)
        {
            statusZh = zh; statusEn = en;
        }

        private static void Notify()
        {
            lock (sync) if (wake != null) wake.Set();
            Action handler = Changed;
            if (handler == null) return;
            try { handler(); } catch { }
        }

        private static bool LoadReceipt(out GpuOcReceipt receipt)
        {
            receipt = null;
            string raw;
            if (!Settings.TryLoadStr(ReceiptKey, out raw)) return false;
            if (raw.Length == 0) return true;
            return GpuOcReceipt.TryDecode(raw, out receipt);
        }

        private static bool SaveReceipt(GpuOcReceipt receipt)
        {
            string value = receipt == null || receipt.IsEmpty ? "" : receipt.Encode();
            if (!Settings.SaveStrDurable(ReceiptKey, value)) return false;
            string check;
            return Settings.TryLoadStr(ReceiptKey, out check) && check == value;
        }

        internal static bool RecoverAtStartup()
        {
            lock (sync)
            {
                GpuOcReceipt receipt;
                if (!LoadReceipt(out receipt))
                {
                    MarkRestorePending();
                    return false;
                }
                if (receipt == null) return true;
                if (!RestoreLocked(receipt, "startup")) { MarkRestorePending(); return false; }
                Settings.SaveStr(SuspendKey, "crash");
                Settings.Save(ActiveKey, false);
                SetStatus("上次运行异常，已完成恢复并暂停超频", "Recovery completed after an abnormal exit. Overclocking paused.");
                Logger.Warn("显卡超频：上次运行没有正常恢复（可能死机、蓝屏、驱动重置或断电），已恢复原值并暂停超频",
                    "GPU overclock: the last run did not restore (possible hang, crash, driver reset or power loss); originals restored and overclocking paused");
                return true;
            }
        }

        internal static void Start()
        {
            lock (sync)
            {
                if (worker != null) return;
                stopping = false;
                wake = new AutoResetEvent(false);
                worker = new Thread(Run) { IsBackground = true, Name = "Pavise GPU overclock", Priority = ThreadPriority.BelowNormal };
                worker.Start();
            }
            StartResetWatcher();
        }

        internal static bool Stop()
        {
            Thread current;
            lock (sync)
            {
                stopping = true;
                current = worker;
                worker = null;
                if (wake != null) wake.Set();
            }
            StopResetWatcher();
            bool joined = current == null || current != Thread.CurrentThread && current.Join(3000);
            lock (sync)
            {
                if (joined && worker == null && wake != null) { wake.Dispose(); wake = null; }
                GpuOcReceipt receipt;
                if (!LoadReceipt(out receipt) || receipt == null && active || receipt != null && !RestoreLocked(receipt, "exit"))
                {
                    MarkRestorePending();
                    return false;
                }
                active = false;
                applied = null;
                return true;
            }
        }

        private static void Run()
        {
            try
            {
                bool startup = Settings.Load(ActiveKey, false) && ApplyAtStartup && SuspendReason.Length == 0;
                if (startup)
                {
                    string reason;
                    if (!Apply(SavedProfile(), false, out reason)) Logger.Warn("显卡超频启动应用失败：" + reason, "GPU overclock startup apply failed: " + reason);
                }
                else if (Settings.Load(ActiveKey, false) && !ApplyAtStartup) Settings.Save(ActiveKey, false);
                while (!stopping)
                {
                    Tick();
                    AutoResetEvent signal = wake;
                    if (signal == null) break;
                    signal.WaitOne(NextWaitMs());
                }
            }
            catch (Exception error)
            {
                Logger.Warn("显卡超频后台线程异常：" + error.GetType().Name, "GPU overclock worker failed: " + error.GetType().Name);
                OnDriverReset();
            }
        }

        private static bool SoftwareCurve
        {
            get { return active && applied != null && applied.FanMode == GpuFanMode.Curve && caps != null && caps.NativeFanCurvePoints == 0; }
        }

        private static int NextWaitMs()
        {
            lock (sync)
            {
                if (stopping) return 0;
                if (caps == null || !active && !fanReleasePending) return Timeout.Infinite;
                long due = active ? nextVerify : long.MaxValue;
                if (SoftwareCurve || fanReleasePending) due = Math.Min(due, nextFan);
                return (int)Math.Max(0, Math.Min(VerifyIntervalMs, due - NowMs));
            }
        }

        internal static bool Apply(GpuOcProfile profile, out string reason)
        {
            return Apply(profile, true, out reason);
        }

        internal static bool EditActive(Action<GpuOcProfile> edit, out string reason)
        {
            return Apply(null, true, out reason, edit);
        }

        private static bool Apply(GpuOcProfile profile, bool user, out string reason, Action<GpuOcProfile> edit = null)
        {
            bool ok;
            lock (sync)
            {
                if (stopping)
                {
                    reason = PerformancePolicy.Text("程序正在退出，已取消显卡写入", "Shutdown in progress. GPU changes cancelled.");
                    return false;
                }
                GpuOcProfile wanted = profile ?? new GpuOcProfile();
                if (edit != null)
                {
                    // Merge partial edits with verified live ownership, never a saved draft.
                    if (active)
                    {
                        bool readable;
                        VerifyLocked(out readable);
                        if (!readable || fanReleasePending || SuspendReason.Length != 0)
                        {
                            reason = PerformancePolicy.Text("无法核实当前显卡配置，未修改", "Could not verify the active GPU settings. Nothing changed.");
                            return false;
                        }
                        if (active) wanted = applied.Clone();
                    }
                    edit(wanted);
                }
                claimingPower = wanted.PowerPercent.HasValue;
                claimingLock = wanted.LockedCore.HasValue;
                try
                {
                    if (!user && (active || HasResidue || SuspendReason.Length > 0 || !Settings.Load(ActiveKey, false)))
                    {
                        reason = PerformancePolicy.Text("超频状态已变化，取消自动应用", "Overclocking state changed. Automatic apply cancelled.");
                        return false;
                    }
                    ok = ApplyLocked(wanted, user, out reason);
                }
                catch (Exception error)
                {
                    reason = PerformancePolicy.Text("显卡驱动调用失败 ", "GPU driver call failed ") + error.GetType().Name;
                    GpuOcReceipt receipt;
                    if (!LoadReceipt(out receipt) || receipt != null && !RestoreLocked(receipt, "apply-exception")) MarkRestorePending();
                    else { Deactivate(); SetStatus(reason, reason); }
                    ok = false;
                }
                finally { claimingPower = claimingLock = false; }
            }
            Notify();
            return ok;
        }

        private static bool ValidFans(GpuOcState state)
        {
            if (state == null || caps.FanCount < 1 || caps.FanCount > 8 || state.FanManual == null || state.FanTarget == null
                || state.FanManual.Length != caps.FanCount || state.FanTarget.Length != caps.FanCount) return false;
            foreach (int target in state.FanTarget) if (target < 0 || target > 100) return false;
            return true;
        }

        private static bool CanRestoreCurve(int[] offsets)
        {
            if (caps.Curve == null || offsets == null || offsets.Length != caps.Curve.Length
                || offsets.Length == 0 || offsets.Length > 255) return false;
            foreach (int offset in offsets)
                if (offset < caps.CurveOffsetMin || offset > caps.CurveOffsetMax) return false;
            return true;
        }

        private static bool ReadOriginals(GpuOcProfile p, out GpuOcState state)
        {
            return driver.Read(caps, out state) && state != null
                && (!p.Core.HasValue || state.HasCore) && (!p.Mem.HasValue || state.HasMem)
                && (!p.PowerPercent.HasValue || state.HasPower) && (!p.TempLimit.HasValue || state.HasTemp)
                && (!p.Voltage.HasValue || state.HasVoltage)
                && (!p.LockedCore.HasValue || caps.Vendor != GpuOcVendor.Amd
                    || driver is IGpuNativeTuning && state.HasCore && state.MinimumCore.HasValue)
                && (p.VfCurve == null && !(p.Core.HasValue && caps.CurveSupported) || CanRestoreCurve(state.CurveOffsets))
                && (p.FanMode == GpuFanMode.Auto || ValidFans(state) && (caps.NativeFanCurvePoints == 0
                    || driver is IGpuNativeTuning && AdlxOcDriver.PlanFans(p, state, caps.NativeFanCurvePoints) != null));
        }

        private static void StageArray(ref int[] original, ref int[] appliedValues, out int[] previous, int[] current, int[] target)
        {
            previous = null;
            if (!SameInts(current, appliedValues)) original = (int[])current.Clone();
            else if (!SameInts(current, target)) previous = appliedValues;
            appliedValues = target;
        }

        private static int[] UniformOffsets(int length, int offset)
        {
            var result = new int[length];
            for (int i = 0; i < length; i++) result[i] = offset;
            return result;
        }

        private static bool ApplyLocked(GpuOcProfile requested, bool user, out string reason)
        {
            if (SuspendReason.Length != 0 || fanReleasePending || !active && HasResidue)
            {
                reason = PerformancePolicy.Text("请先完成恢复并解除暂停", "Finish recovery and clear the pause before applying");
                return false;
            }
            if (!EnsureCaps(out reason)) { SetStatus("不可用：" + reason, "Unavailable: " + reason); return false; }
            if ((!user || requested.Bound) && !requested.Matches(caps))
            {
                if (!user)
                {
                    Settings.Save(ActiveKey, false);
                    SetStatus("配置与当前显卡不匹配，已取消自动应用", "GPU identity mismatch. Automatic apply cancelled.");
                }
                reason = PerformancePolicy.Text("请确认当前显卡并重新保存配置", "Check the current GPU and save the profile again.");
                return false;
            }
            GpuOcProfile p = requested.ClampTo(caps);
            p.BindTo(caps);
            // ADLX locks by moving both bounds. Keep the user's independent maximum for unlock.
            int? coreTarget = caps.Vendor == GpuOcVendor.Amd && p.LockedCore.HasValue ? p.LockedCore : p.Core;
            if (requested.Core.HasValue && !p.Core.HasValue && p.VfCurve == null || requested.Mem.HasValue && !p.Mem.HasValue
                || requested.PowerPercent.HasValue && !p.PowerPercent.HasValue || requested.TempLimit.HasValue && !p.TempLimit.HasValue
                || requested.Voltage.HasValue && !p.Voltage.HasValue || requested.LockedCore.HasValue && !p.LockedCore.HasValue
                || requested.VfCurve != null && (p.VfCurve == null || p.VfCurve.Count == 0)
                || requested.FanMode != p.FanMode || !Enum.IsDefined(typeof(GpuFanMode), p.FanMode))
            {
                reason = PerformancePolicy.Text("此配置包含当前显卡不支持的项目", "This profile contains unsupported GPU settings");
                return false;
            }
            if (p.IsEmpty) return ResetLocked(out reason);
            GpuOcReceipt receipt;
            if (!LoadReceipt(out receipt) || active && receipt == null)
            {
                reason = PerformancePolicy.Text("恢复记录损坏，未修改", "Recovery record is invalid; nothing changed");
                SetStatus(reason, reason);
                return false;
            }
            if (receipt != null && !receipt.Matches(caps))
            {
                MarkRestorePending();
                reason = PerformancePolicy.Text("旧显卡的恢复记录未结清", "The previous GPU's recovery record is unresolved");
                return false;
            }
            GpuOcState state;
            if (!ReadOriginals(p, out state))
            {
                reason = PerformancePolicy.Text("原始设置读取不完整，未应用", "Could not read all original GPU settings. Profile not applied.");
                return false;
            }
            int fanTemp = -1;
            if (p.FanMode == GpuFanMode.Curve && caps.NativeFanCurvePoints == 0)
            {
                var sample = new GpuTelemetry();
                if (!ReadTelemetry(sample) || !ValidTemperature(sample.TempC))
                {
                    reason = PerformancePolicy.Text("无法读取温度，未启动风扇曲线", "GPU temperature unavailable. Fan curve not started.");
                    return false;
                }
                fanTemp = sample.TempC;
            }
            bool releasePower = p.PowerPercent.HasValue && (receipt == null || receipt.Power == null);
            bool releaseLock = p.LockedCore.HasValue && (receipt == null || !receipt.LockApplied);
            if (releasePower && !ReleaseLaboratory(true) || releaseLock && !ReleaseLaboratory(false))
            {
                reason = PerformancePolicy.Text("实验室的显卡设置还没恢复，未修改", "The laboratory GPU setting is not restored yet; nothing changed");
                SetStatus(reason, reason);
                return false;
            }
            if ((releasePower || releaseLock) && !ReadOriginals(p, out state))
            {
                reason = PerformancePolicy.Text("读取显卡当前设置失败", "Could not read the GPU's current settings");
                SetStatus(reason, reason);
                return false;
            }
            if (receipt == null) receipt = new GpuOcReceipt { Vendor = caps.Vendor, DeviceId = caps.DeviceId };
            var drop = new List<string>();
            if (receipt.Core != null && (!coreTarget.HasValue || receipt.MinimumCore != null && !p.LockedCore.HasValue)) drop.Add("core");
            if (receipt.Mem != null && !p.Mem.HasValue) drop.Add("mem");
            if (receipt.Power != null && !p.PowerPercent.HasValue) drop.Add("power");
            if (receipt.Temp != null && !p.TempLimit.HasValue) drop.Add("temp");
            if (receipt.LockApplied && !p.LockedCore.HasValue) drop.Add("lock");
            if (receipt.Voltage != null && !p.Voltage.HasValue) drop.Add("voltage");
            if (receipt.CurveOriginal != null && (receipt.Core != null ? !p.Core.HasValue : p.VfCurve == null)) drop.Add("curve");
            if (receipt.FansTouched && p.FanMode == GpuFanMode.Auto) drop.Add("fan");
            if (drop.Count > 0 && !RestoreItemsLocked(receipt, drop, state))
            {
                reason = PerformancePolicy.Text("恢复取消的项目失败", "Could not restore the items that were turned off");
                MarkRestorePending();
                return false;
            }
            if (drop.Count > 0 && !ReadOriginals(p, out state))
            {
                reason = PerformancePolicy.Text("读取显卡当前设置失败", "Could not read the GPU's current settings");
                if (receipt.IsEmpty) { Deactivate(); SetStatus(reason, reason); }
                else MarkRestorePending();
                return false;
            }
            if (p.Voltage.HasValue) receipt.Voltage = GpuOcReceipt.Item.Stage(receipt.Voltage, state.Voltage, p.Voltage.Value);
            if (p.VfCurve != null || p.Core.HasValue && caps.CurveSupported)
            {
                // A global core offset can overwrite an existing per-voltage curve.
                int[] target = p.VfCurve != null ? GpuOcProfile.ExpandCurve(p.VfCurve, caps.Curve)
                    : UniformOffsets(caps.Curve.Length, p.Core.Value);
                StageArray(ref receipt.CurveOriginal, ref receipt.CurveApplied, out receipt.CurvePrevious, state.CurveOffsets, target);
            }
            if (coreTarget.HasValue) receipt.Core = GpuOcReceipt.Item.Stage(receipt.Core, state.Core, coreTarget.Value);
            if (p.Mem.HasValue) receipt.Mem = GpuOcReceipt.Item.Stage(receipt.Mem, state.Mem, p.Mem.Value);
            if (p.PowerPercent.HasValue)
                receipt.Power = GpuOcReceipt.Item.Stage(receipt.Power, state.PowerRaw, caps.PowerRawFromPercent(p.PowerPercent.Value));
            if (p.TempLimit.HasValue) receipt.Temp = GpuOcReceipt.Item.Stage(receipt.Temp, state.TempLimit, p.TempLimit.Value);
            if (p.LockedCore.HasValue)
            {
                receipt.LockApplied = true;
                if (caps.Vendor == GpuOcVendor.Amd)
                    receipt.MinimumCore = GpuOcReceipt.Item.Stage(receipt.MinimumCore, state.MinimumCore.Value, p.LockedCore.Value);
            }
            if (p.FanMode != GpuFanMode.Auto && caps.NativeFanCurvePoints > 0)
            {
                StageArray(ref receipt.NativeFanOriginal, ref receipt.NativeFanApplied, out receipt.NativeFanPrevious,
                    state.NativeFans, AdlxOcDriver.PlanFans(p, state, caps.NativeFanCurvePoints));
            }
            if (p.FanMode != GpuFanMode.Auto && !receipt.FansTouched)
            {
                receipt.FansTouched = true;
                receipt.FanManual = (bool[])state.FanManual.Clone();
                receipt.FanTarget = (int[])state.FanTarget.Clone();
            }
            if (receipt.IsEmpty || !SaveReceipt(receipt))
            {
                reason = PerformancePolicy.Text("恢复记录保存失败，未修改", "The recovery record could not be saved; nothing changed");
                if (drop.Count != 0 || active || HasResidue) MarkRestorePending();
                else SetStatus(reason, reason);
                return false;
            }
            var failed = new List<string>();
            if (receipt.Power != null && !driver.SetPowerRaw(caps, receipt.Power.Applied)) failed.Add(PerformancePolicy.Text("功耗上限", "power limit"));
            if (receipt.Temp != null && !driver.SetTempLimit(caps, (int)receipt.Temp.Applied)) failed.Add(PerformancePolicy.Text("温度上限", "temperature limit"));
            if (p.Voltage.HasValue && receipt.Voltage == null) failed.Add(PerformancePolicy.Text("核心电压", "core voltage"));
            if (p.VfCurve != null && receipt.CurveApplied == null) failed.Add(PerformancePolicy.Text("电压频率曲线", "voltage-frequency curve"));
            if (receipt.Voltage != null && !driver.SetVoltage(caps, (int)receipt.Voltage.Applied)) failed.Add(PerformancePolicy.Text("核心电压", "core voltage"));
            if (receipt.Core != null && receipt.MinimumCore == null && !driver.SetCore(caps, (int)receipt.Core.Applied)) failed.Add(PerformancePolicy.Text("核心频率", "core clock"));
            if (p.LockedCore.HasValue && !driver.SetLockedCore(caps, p.LockedCore.Value)) failed.Add(PerformancePolicy.Text("锁定频率", "locked clock"));
            if (receipt.Mem != null && !driver.SetMem(caps, (int)receipt.Mem.Applied)) failed.Add(PerformancePolicy.Text("显存频率", "memory clock"));
            if (p.VfCurve != null && !driver.SetCurveOffsets(caps, receipt.CurveApplied)) failed.Add(PerformancePolicy.Text("电压频率曲线", "voltage-frequency curve"));
            int fanSpeed = fanTemp >= 0 ? GpuOcProfile.CurveSpeed(p.FanCurve, fanTemp) : p.FanMode == GpuFanMode.Fixed ? p.FanFixed : -1;
            if (fanSpeed >= 0 && caps.NativeFanCurvePoints == 0 && !SetAllFans(fanSpeed)) failed.Add(PerformancePolicy.Text("风扇转速", "fan speed"));
            if (receipt.NativeFanApplied != null && !((IGpuNativeTuning)driver).SetNativeFans(caps, receipt.NativeFanApplied))
                failed.Add(PerformancePolicy.Text("风扇曲线", "fan curve"));
            bool adjustedCurve = false;
            GpuOcState check;
            if (failed.Count == 0 && driver.Read(caps, out check) && check != null)
            {
                if (fanSpeed >= 0 && caps.NativeFanCurvePoints == 0 && !FansMatch(check))
                    failed.Add(PerformancePolicy.Text("风扇转速核验", "fan speed check"));
                if (receipt.NativeFanApplied != null && !SameInts(check.NativeFans, receipt.NativeFanApplied))
                    failed.Add(PerformancePolicy.Text("风扇曲线核验", "fan curve check"));
                if (receipt.MinimumCore != null && check.MinimumCore != receipt.MinimumCore.Applied)
                    failed.Add(PerformancePolicy.Text("核心最低频率核验", "minimum clock check"));
                if (receipt.Core != null && (!check.HasCore || check.Core != receipt.Core.Applied)) failed.Add(PerformancePolicy.Text("核心频率核验", "core clock check"));
                if (receipt.Mem != null && (!check.HasMem || check.Mem != receipt.Mem.Applied)) failed.Add(PerformancePolicy.Text("显存频率核验", "memory clock check"));
                if (receipt.Power != null && (!check.HasPower || check.PowerRaw != receipt.Power.Applied)) failed.Add(PerformancePolicy.Text("功耗上限核验", "power limit check"));
                if (receipt.Temp != null && (!check.HasTemp || check.TempLimit != receipt.Temp.Applied)) failed.Add(PerformancePolicy.Text("温度上限核验", "temperature limit check"));
                if (receipt.Voltage != null && (!check.HasVoltage || check.Voltage != receipt.Voltage.Applied)) failed.Add(PerformancePolicy.Text("核心电压核验", "core voltage check"));
                if (receipt.CurveApplied != null && !SameInts(check.CurveOffsets, receipt.CurveApplied))
                {
                    // Some drivers leave the V/F table unchanged when changing the global offset.
                    if (receipt.Core != null && SameInts(check.CurveOffsets, state.CurveOffsets))
                    {
                        receipt.CurveApplied = (int[])check.CurveOffsets.Clone();
                        adjustedCurve = true;
                    }
                    else failed.Add(PerformancePolicy.Text("电压频率曲线核验", "voltage-frequency curve check"));
                }
            }
            else if (failed.Count == 0) failed.Add(PerformancePolicy.Text("回读", "read-back"));
            if (failed.Count == 0 && (receipt.CommitTargets() || adjustedCurve) && !SaveReceipt(receipt))
                failed.Add(PerformancePolicy.Text("保存恢复记录", "saving recovery record"));
            if (failed.Count == 0 && user && !Settings.SaveStr(CurrentKey, p.Encode()))
                failed.Add(PerformancePolicy.Text("保存配置", "saving profile"));
            if (failed.Count > 0)
            {
                reason = PerformancePolicy.Text("驱动拒绝或核验失败：", "Driver rejected the change or verification failed: ") + string.Join(PerformancePolicy.Text("、", ", "), failed.ToArray());
                bool restored = RestoreLocked(receipt, "apply-failed");
                if (!restored) MarkRestorePending();
                else
                {
                    Deactivate();
                    SetStatus(reason + "，已完成恢复", reason + ". Recovery completed.");
                }
                Logger.Warn("显卡超频应用失败：" + reason, "GPU overclock apply failed: " + reason);
                return false;
            }
            applied = p;
            lastFanTemp = fanTemp;
            lastFanSpeed = fanSpeed;
            fanFailures = 0;
            nextFan = NowMs + FanIntervalMs;
            active = true;
            Settings.Save(ActiveKey, true);
            nextVerify = NowMs + VerifyIntervalMs;
            SetStatus("已生效", "Applied");
            Logger.Info("显卡超频已生效：" + Describe(p), "GPU overclock applied: " + Describe(p));
            reason = "";
            return true;
        }

        private static bool ReleaseLaboratory(bool power)
        {
#if PAVISE_GPU_OC_CHECKS
            return true;
#else
            try { return LaboratoryGpu.ReleaseFor(power); }
            catch { return false; }
#endif
        }

        internal static bool Reset(out string reason)
        {
            bool ok;
            lock (sync) ok = ResetLocked(out reason);
            Notify();
            return ok;
        }

        private static void Deactivate()
        {
            active = false;
            applied = null;
            Settings.Save(ActiveKey, false);
        }

        private static void MarkRestorePending()
        {
            if (ownedFanTargets != null && caps != null && caps.NativeFanCurvePoints == 0 && !fanReleasePending)
                ReleaseFans(null, true);
            Deactivate();
            Settings.SaveStr(SuspendKey, "restore-pending");
            SetStatus("超频已暂停，恢复未完成，请重试恢复", "Overclocking paused. Recovery pending. Retry reset.");
            Logger.Warn("显卡超频恢复未完成，保留恢复记录并暂停超频", "GPU overclock recovery pending. Record retained and overclocking paused.");
        }

        private static bool ResetLocked(out string reason)
        {
            reason = "";
            GpuOcReceipt receipt;
            if (!LoadReceipt(out receipt) || active && receipt == null || receipt != null && !RestoreLocked(receipt, "reset"))
            {
                MarkRestorePending();
                reason = Status;
                return false;
            }
            Deactivate();
            ForgetFans();
            Settings.SaveStr(CurrentKey, new GpuOcProfile().Encode());
            if (SuspendReason == "restore-pending") Settings.SaveStr(SuspendKey, "");
            SetStatus("未启用", "Off");
            return true;
        }

        internal static bool ClearSuspend()
        {
            lock (sync)
            {
                if (SuspendReason.Length == 0) return true;
                if ((!active && HasResidue) || fanReleasePending || !Settings.SaveStr(SuspendKey, "")) return false;
                if (!active) SetStatus("未启用", "Off");
            }
            Notify();
            return true;
        }

        private static bool RestoreLocked(GpuOcReceipt receipt, string phase)
        {
            if (receipt == null) return true;
            try
            {
                if (!receipt.Matches(caps))
                {
                    string ignored;
                    driver = null; caps = null;
                    if (!EnsureCaps(out ignored) || !receipt.Matches(caps))
                    {
                        Logger.Warn("显卡超频恢复时未找到原显卡，保留恢复记录", "Original GPU unavailable. Recovery record retained.");
                        return false;
                    }
                }
                GpuOcState state;
                if (!driver.Read(caps, out state) || state == null) return false;
                bool ok = RestoreItemsLocked(receipt, new List<string> { "curve", "core", "mem", "voltage", "power", "temp", "lock", "fan" }, state);
                if (ok) Logger.Info("显卡超频已完成恢复（" + phase + "）", "GPU overclock recovery completed (" + phase + ")");
                return ok;
            }
            catch (Exception error)
            {
                Logger.Warn("显卡超频恢复失败 " + error.GetType().Name, "GPU overclock recovery failed " + error.GetType().Name);
                return false;
            }
        }

        private static bool RestoreValue(ref GpuOcReceipt.Item item, GpuOcState state, Func<GpuOcState, long?> read,
            Func<long, bool> write, List<Func<GpuOcState, bool>> verify)
        {
            if (item == null) return true;
            long? value = read(state);
            if (!value.HasValue) return false;
            long original = item.Original;
            if (item.Owns(value.Value) && value.Value != original)
            {
                if (!write(original)) return false;
                verify.Add(s => read(s) == original);
            }
            item = null;
            return true;
        }

        // A scalar write can change the whole table. Keep both originals until both reads agree.
        private static bool RestoreCurve(GpuOcReceipt receipt, GpuOcState state)
        {
            int[] original = receipt.CurveOriginal;
            var core = receipt.Core;
            if (state.CurveOffsets == null || state.CurveOffsets.Length != original.Length || core != null && !state.HasCore) return false;
            bool ownsCurve = SameInts(state.CurveOffsets, receipt.CurveApplied) || SameInts(state.CurveOffsets, receipt.CurvePrevious);
            bool externalCore = core != null && !core.Owns(state.Core) && state.Core != core.Original;
            bool halfway = core != null && state.Core == core.Original
                && SameInts(state.CurveOffsets, UniformOffsets(original.Length, (int)core.Original));
            if (!externalCore && (ownsCurve || halfway || SameInts(state.CurveOffsets, original)))
            {
                if (core != null && state.Core != core.Original)
                {
                    if (!driver.SetCore(caps, (int)core.Original) || !driver.Read(caps, out state) || state == null
                        || !state.HasCore || state.Core != core.Original || state.CurveOffsets == null) return false;
                }
                if (!SameInts(state.CurveOffsets, original))
                {
                    if (!driver.SetCurveOffsets(caps, original) || !driver.Read(caps, out state) || state == null
                        || !SameInts(state.CurveOffsets, original) || core != null && (!state.HasCore || state.Core != core.Original)) return false;
                }
            }
            receipt.Core = null;
            receipt.CurveOriginal = receipt.CurveApplied = receipt.CurvePrevious = null;
            return true;
        }

        private static bool RestoreMinimumCore(GpuOcReceipt receipt, GpuOcState state, List<Func<GpuOcState, bool>> verify)
        {
            var native = driver as IGpuNativeTuning;
            if (native == null || !state.HasCore || !state.MinimumCore.HasValue) return false;
            // Raise the upper bound first if the original minimum exceeds the locked frequency.
            if (receipt.MinimumCore.Original > state.Core && !RestoreValue(ref receipt.Core, state,
                s => s.HasCore ? (long?)s.Core : null, v => driver.SetCore(caps, (int)v), verify)) return false;
            return RestoreValue(ref receipt.MinimumCore, state, s => s.MinimumCore,
                v => native.SetMinimumCore(caps, (int)v), verify);
        }

        private static bool RestoreItemsLocked(GpuOcReceipt receipt, List<string> items, GpuOcState state)
        {
            bool ok = true;
            var verify = new List<Func<GpuOcState, bool>>();
            if (items.Contains("mem"))
                ok &= RestoreValue(ref receipt.Mem, state, s => s.HasMem ? (long?)s.Mem : null, v => driver.SetMem(caps, (int)v), verify);
            if (items.Contains("curve") && receipt.CurveOriginal != null)
                ok &= RestoreCurve(receipt, state);
            if (items.Contains("voltage"))
                ok &= RestoreValue(ref receipt.Voltage, state, s => s.HasVoltage ? (long?)s.Voltage : null, v => driver.SetVoltage(caps, (int)v), verify);
            if (items.Contains("lock") && receipt.LockApplied)
            {
                if (receipt.MinimumCore != null ? RestoreMinimumCore(receipt, state, verify) : driver.ResetLockedCore(caps))
                    receipt.LockApplied = false;
                else ok = false;
            }
            if (items.Contains("core") && receipt.CurveOriginal == null && receipt.MinimumCore == null)
                ok &= RestoreValue(ref receipt.Core, state, s => s.HasCore ? (long?)s.Core : null, v => driver.SetCore(caps, (int)v), verify);
            if (items.Contains("temp"))
                ok &= RestoreValue(ref receipt.Temp, state, s => s.HasTemp ? (long?)s.TempLimit : null, v => driver.SetTempLimit(caps, (int)v), verify);
            if (items.Contains("power"))
                ok &= RestoreValue(ref receipt.Power, state, s => s.HasPower ? (long?)s.PowerRaw : null, v => driver.SetPowerRaw(caps, v), verify);
            if (items.Contains("fan") && receipt.FansTouched)
            {
                if (RestoreFans(receipt, state, fanReleasePending)) receipt.ForgetFanTargets();
                else ok = false;
            }
            if (verify.Count != 0)
            {
                GpuOcState check;
                if (!driver.Read(caps, out check) || check == null || !verify.TrueForAll(matches => matches(check))) return false;
            }
            if (!SaveReceipt(receipt)) return false;
            if (!receipt.FansTouched) ForgetFans();
            return ok;
        }

        private static bool SameInts(int[] a, int[] b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static void ForgetFans()
        {
            ownedFanTargets = null;
            lastFanSpeed = lastFanTemp = -1;
            fanFailures = 0;
            fanReleasePending = false;
        }

        private static bool FansMatch(GpuOcState state)
        {
            if (!ValidFans(state) || ownedFanTargets == null || ownedFanTargets.Length != caps.FanCount) return false;
            for (int i = 0; i < caps.FanCount; i++)
                if (!state.FanManual[i] || state.FanTarget[i] != ownedFanTargets[i]) return false;
            return true;
        }

        private static bool SetAllFans(int percent)
        {
            if (caps.FanCount < 1 || percent < 0 || percent > 100) return false;
            if (ownedFanTargets == null || ownedFanTargets.Length != caps.FanCount)
            {
                ownedFanTargets = new int[caps.FanCount];
                for (int i = 0; i < caps.FanCount; i++) ownedFanTargets[i] = -1;
            }
            for (int i = 0; i < caps.FanCount; i++)
            {
                if (!driver.SetFanPercent(caps, i, percent)) return false;
                ownedFanTargets[i] = percent;
            }
            return true;
        }

        private static bool RestoreFans(GpuOcReceipt receipt, GpuOcState state, bool automatic)
        {
            if (receipt.NativeFanOriginal != null)
            {
                var native = driver as IGpuNativeTuning;
                if (native == null || state.NativeFans == null || state.NativeFans.Length != receipt.NativeFanOriginal.Length) return false;
                if (SameInts(state.NativeFans, receipt.NativeFanOriginal)
                    || !SameInts(state.NativeFans, receipt.NativeFanApplied) && !SameInts(state.NativeFans, receipt.NativeFanPrevious)) return true;
                GpuOcState confirmed;
                return native.SetNativeFans(caps, receipt.NativeFanOriginal) && driver.Read(caps, out confirmed)
                    && confirmed != null && SameInts(confirmed.NativeFans, receipt.NativeFanOriginal);
            }
            if (!ValidFans(state) || receipt.FanManual.Length != caps.FanCount || receipt.FanTarget.Length != caps.FanCount
                || ownedFanTargets != null && ownedFanTargets.Length != caps.FanCount) return false;
            if (caps.NativeFanCurvePoints > 0) return driver.SetFanAuto(caps, 0);
            int written = 0;
            bool ok = true;
            for (int i = 0; i < caps.FanCount; i++)
            {
                if (ownedFanTargets != null && (!state.FanManual[i] || state.FanTarget[i] != ownedFanTargets[i])) continue;
                bool manual = !automatic && receipt.FanManual[i];
                if (manual == state.FanManual[i] && (!manual || state.FanTarget[i] == receipt.FanTarget[i])) continue;
                if (manual ? driver.SetFanPercent(caps, i, receipt.FanTarget[i]) : driver.SetFanAuto(caps, i)) written |= 1 << i;
                else ok = false;
            }
            if (written == 0) return ok;
            GpuOcState check;
            if (!driver.Read(caps, out check) || !ValidFans(check)) return false;
            for (int i = 0; i < caps.FanCount; i++)
            {
                if ((written & (1 << i)) == 0) continue;
                bool manual = !automatic && receipt.FanManual[i];
                if (check.FanManual[i] != manual || manual && check.FanTarget[i] != receipt.FanTarget[i]) return false;
            }
            return ok;
        }

        internal static GpuFanPoint[] NativeCurve(List<GpuFanPoint> curve, int points)
        {
            var result = new GpuFanPoint[points];
            int low = curve[0].TempC, high = curve[curve.Count - 1].TempC;
            for (int i = 0; i < points; i++)
            {
                int t = points == 1 ? high : low + (high - low) * i / (points - 1);
                result[i] = new GpuFanPoint(t, GpuOcProfile.CurveSpeed(curve, t));
            }
            return result;
        }

        private static void Tick()
        {
            bool changed = false;
            lock (sync)
            {
                if (stopping || (!active && !fanReleasePending) || caps == null) return;
                long now = NowMs;
                if (now >= nextFan)
                {
                    if (fanReleasePending) changed = ReleaseFans(null, true);
                    else if (SoftwareCurve)
                    {
                        nextFan = now + FanIntervalMs;
                        changed = FanStep();
                    }
                }
                if (active && now >= nextVerify)
                {
                    nextVerify = now + VerifyIntervalMs;
                    try { bool readable; changed |= VerifyLocked(out readable); }
                    catch (Exception error)
                    {
                        Logger.RepeatedInfo("gpu-oc-verify", "GPU verification failed " + error.GetType().Name);
                    }
                }
            }
            if (changed) Notify();
        }

#if PAVISE_GPU_OC_CHECKS
        internal static void TickForTest() { Tick(); }
        internal static int WaitForTest() { return NextWaitMs(); }
#endif

        private static bool ValidTemperature(int celsius)
        {
            return celsius >= 0 && celsius <= 150;
        }

        private static bool ReleaseFans(GpuOcState state, bool fault)
        {
            bool retry = fanReleasePending;
            if (applied != null) applied.FanMode = GpuFanMode.Auto;
            fanReleasePending = true;
            nextFan = NowMs + (retry ? VerifyIntervalMs : FanIntervalMs);
            Settings.Save(ActiveKey, false);
            try
            {
                GpuOcReceipt receipt;
                if (LoadReceipt(out receipt) && receipt != null && receipt.FansTouched
                    && receipt.Matches(caps)
                    && (ValidFans(state) || driver.Read(caps, out state)) && RestoreFans(receipt, state, true))
                {
                    receipt.ForgetFanTargets();
                    if (SaveReceipt(receipt))
                    {
                        ForgetFans();
                        if (applied != null) SaveRemainingProfile();
                        if (receipt.IsEmpty) Deactivate();
                        if (SuspendReason == "restore-pending")
                            SetStatus("风扇已交还驱动，其他项目恢复待重试", "Fans released to the driver. GPU recovery is still pending.");
                        else if (fault)
                            SetStatus("风扇曲线异常，已停止曲线并交还自动控制", "Fan curve stopped. The driver now controls the fans.");
                        else
                            SetStatus("其他程序已接管风扇，已停止调速", "External control detected. Pavise yielded the fans.");
                        Logger.Warn(statusZh, statusEn);
                        return true;
                    }
                }
            }
            catch (Exception error)
            {
                Logger.RepeatedInfo("gpu-fan-release", "GPU fan release failed " + error.GetType().Name);
            }
            if (applied == null || applied.IsEmpty) active = false;
            SetStatus("已停止调速，风扇自动控制尚未核实，正在重试", "Fan curve stopped. Returning fans to automatic control is pending.");
            if (!retry) Logger.Warn(statusZh, statusEn);
            return !retry;
        }

        private static bool FanStep()
        {
            GpuOcState state = null;
            int temperature = -1;
            try
            {
                var sampler = driver as IGpuFanSampler;
                if (sampler != null)
                {
                    if (!sampler.ReadFans(caps, out state, out temperature)) state = null;
                }
                else
                {
                    if (!driver.Read(caps, out state)) state = null;
                    var sample = new GpuTelemetry();
                    if (ReadTelemetry(sample)) temperature = sample.TempC;
                }
            }
            catch { state = null; }
            if (ValidFans(state) && !FansMatch(state)) return ReleaseFans(state, false);
            if (!ValidFans(state) || !ValidTemperature(temperature))
                return ++fanFailures >= FanFailureLimit && ReleaseFans(state, true);
            fanFailures = 0;
            int speed = GpuOcProfile.CurveSpeed(applied.FanCurve, temperature);
            if (speed < 0) return ReleaseFans(state, true);
            if (speed == lastFanSpeed || speed < lastFanSpeed && temperature > lastFanTemp - FanHysteresisC) return false;
            try
            {
                if (SetAllFans(speed))
                {
                    lastFanSpeed = speed;
                    lastFanTemp = temperature;
                    return false;
                }
            }
            catch { }
            return ReleaseFans(null, true);
        }

        private static void SaveRemainingProfile()
        {
            if (!Settings.SaveStr(CurrentKey, applied.Encode())) Settings.Save(ActiveKey, false);
            Settings.SaveStr(SlotKey, "");
        }

        private static bool VerifyLocked(out bool readable)
        {
            readable = false;
            GpuOcReceipt receipt;
            GpuOcState state;
            if (!LoadReceipt(out receipt) || receipt == null || !receipt.Matches(caps) || !driver.Read(caps, out state) || state == null) return false;
            readable = (receipt.Core == null || state.HasCore) && (receipt.Mem == null || state.HasMem)
                && (receipt.Power == null || state.HasPower) && (receipt.Temp == null || state.HasTemp)
                && (receipt.Voltage == null || state.HasVoltage) && (receipt.MinimumCore == null || state.MinimumCore.HasValue)
                && (receipt.CurveApplied == null || state.CurveOffsets != null && state.CurveOffsets.Length == receipt.CurveApplied.Length)
                && (!receipt.FansTouched || ValidFans(state)) && (receipt.NativeFanApplied == null
                    || state.NativeFans != null && state.NativeFans.Length == receipt.NativeFanApplied.Length);
            var yielded = new List<string>();
            bool changedCore = receipt.Core != null && state.HasCore && state.Core != receipt.Core.Applied;
            bool changedCurve = receipt.CurveApplied != null && state.CurveOffsets != null
                && state.CurveOffsets.Length == receipt.CurveApplied.Length && !SameInts(state.CurveOffsets, receipt.CurveApplied);
            if (changedCore || changedCurve)
            {
                receipt.Core = null;
                receipt.CurveOriginal = receipt.CurveApplied = receipt.CurvePrevious = null;
                yielded.Add(changedCore ? PerformancePolicy.Text("核心频率", "core clock")
                    : PerformancePolicy.Text("电压频率曲线", "voltage-frequency curve"));
            }
            if (receipt.MinimumCore != null && state.MinimumCore.HasValue && state.MinimumCore != receipt.MinimumCore.Applied)
            {
                receipt.MinimumCore = null;
                receipt.LockApplied = false;
                yielded.Add(PerformancePolicy.Text("核心最低频率", "minimum clock"));
            }
            if (receipt.NativeFanApplied != null && state.NativeFans != null && state.NativeFans.Length == receipt.NativeFanApplied.Length
                && !SameInts(state.NativeFans, receipt.NativeFanApplied))
            {
                receipt.ForgetFanTargets();
                yielded.Add(PerformancePolicy.Text("风扇曲线", "fan curve"));
            }
            if (receipt.Mem != null && state.HasMem && state.Mem != receipt.Mem.Applied) { receipt.Mem = null; yielded.Add(PerformancePolicy.Text("显存频率", "memory clock")); }
            if (receipt.Power != null && state.HasPower && state.PowerRaw != receipt.Power.Applied) { receipt.Power = null; yielded.Add(PerformancePolicy.Text("功耗上限", "power limit")); }
            if (receipt.Temp != null && state.HasTemp && state.TempLimit != receipt.Temp.Applied) { receipt.Temp = null; yielded.Add(PerformancePolicy.Text("温度上限", "temperature limit")); }
            if (receipt.Voltage != null && state.HasVoltage && state.Voltage != receipt.Voltage.Applied) { receipt.Voltage = null; yielded.Add(PerformancePolicy.Text("核心电压", "core voltage")); }
            bool release = receipt.FansTouched && applied.FanMode != GpuFanMode.Auto && caps.NativeFanCurvePoints == 0
                && ValidFans(state) && !FansMatch(state);
            if (yielded.Count == 0) return release && ReleaseFans(state, false);
            if (!SaveReceipt(receipt))
            {
                if (SoftwareCurve) ReleaseFans(state, true);
                MarkRestorePending();
                return true;
            }
            if (receipt.Core == null) applied.Core = null;
            if (receipt.Mem == null) applied.Mem = null;
            if (receipt.Power == null) applied.PowerPercent = null;
            if (receipt.Temp == null) applied.TempLimit = null;
            if (receipt.Voltage == null) applied.Voltage = null;
            if (receipt.CurveApplied == null) applied.VfCurve = null;
            if (!receipt.LockApplied || caps.Vendor == GpuOcVendor.Amd && receipt.Core == null) applied.LockedCore = null;
            if (!receipt.FansTouched) applied.FanMode = GpuFanMode.Auto;
            SaveRemainingProfile();
            string list = string.Join(PerformancePolicy.Text("、", ", "), yielded.ToArray());
            SetStatus("其他程序改动了" + list + "，已让出这些项", "Another program changed the " + list + "; those items were yielded");
            Logger.Warn("显卡超频：外部改动了" + list + "，已让出", "GPU overclock: the " + list + " changed externally and were yielded");
            if (receipt.IsEmpty) Deactivate();
            if (release) ReleaseFans(state, false);
            return true;
        }

        private static void StartResetWatcher()
        {
#if !PAVISE_GPU_OC_CHECKS
            try
            {
                var query = new EventLogQuery("System", PathType.LogName, "*[System[(EventID=4101)]]");
                var watcher = new EventLogWatcher(query);
                watcher.EventRecordWritten += delegate(object sender, EventRecordWrittenEventArgs e)
                {
                    try { if (e.EventRecord != null) e.EventRecord.Dispose(); } catch { }
                    OnDriverReset();
                };
                watcher.Enabled = true;
                lock (sync) resetWatcher = watcher;
            }
            catch (Exception error)
            {
                Logger.Warn("显卡驱动重置监视不可用：" + error.GetType().Name, "GPU driver reset watcher unavailable: " + error.GetType().Name);
            }
#endif
        }

        private static void StopResetWatcher()
        {
            EventLogWatcher watcher;
            lock (sync) { watcher = resetWatcher; resetWatcher = null; }
            if (watcher == null) return;
            try { watcher.Enabled = false; watcher.Dispose(); } catch { }
        }

        internal static bool SuspendForDeviceRestart()
        {
            bool restored;
            lock (sync)
            {
                if (!active) return false;
                GpuOcReceipt receipt;
                restored = LoadReceipt(out receipt) && receipt != null && RestoreLocked(receipt, "device-restart");
                active = false;
                applied = null;
                if (restored) SetStatus("显卡驱动重启中，已完成临时恢复", "The GPU driver is restarting. Temporary recovery completed.");
                else MarkRestorePending();
            }
            Notify();
            return restored;
        }

        internal static void ResumeAfterDeviceRestart(bool wasActive)
        {
            if (!wasActive) return;
            lock (sync)
            {
                if (active || stopping || HasResidue || SuspendReason.Length > 0) return;
                driver = null; caps = null;
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                Thread.Sleep(3000);
                if (stopping || SuspendReason.Length > 0) return;
                string reason;
                if (!Apply(SavedProfile(), false, out reason))
                    Logger.Warn("显卡驱动重启后重新应用超频失败：" + reason, "Re-applying the GPU overclock after a driver restart failed: " + reason);
            });
        }

        internal static void OnDriverReset()
        {
            lock (sync)
            {
                if (!active) return;
                GpuOcReceipt receipt;
                if (!LoadReceipt(out receipt) || receipt == null || !RestoreLocked(receipt, "driver-reset")) MarkRestorePending();
                else
                {
                    Deactivate();
                    Settings.SaveStr(SuspendKey, "driver-reset");
                    SetStatus("检测到驱动重置，已完成恢复并暂停超频", "GPU driver reset detected. Recovery completed and overclocking paused.");
                    Logger.Warn(statusZh, statusEn);
                }
            }
            Notify();
        }

        internal static bool ReadTelemetry(GpuTelemetry telemetry)
        {
            IGpuOcDriver d;
            GpuOcCaps c;
            lock (sync)
            {
                string ignored;
                if (!EnsureCaps(out ignored)) return false;
                d = driver; c = caps;
            }
            try { return d.ReadTelemetry(c, telemetry); }
            catch { return false; }
        }

        internal static string Describe(GpuOcProfile p)
        {
            var parts = new List<string>();
            if (p.Core.HasValue) parts.Add("core=" + p.Core.Value.ToString(CultureInfo.InvariantCulture));
            if (p.Mem.HasValue) parts.Add("mem=" + p.Mem.Value.ToString(CultureInfo.InvariantCulture));
            if (p.PowerPercent.HasValue) parts.Add("power=" + p.PowerPercent.Value.ToString(CultureInfo.InvariantCulture) + "%");
            if (p.TempLimit.HasValue) parts.Add("temp=" + p.TempLimit.Value.ToString(CultureInfo.InvariantCulture) + "C");
            if (p.LockedCore.HasValue) parts.Add("lock=" + p.LockedCore.Value.ToString(CultureInfo.InvariantCulture));
            if (p.Voltage.HasValue) parts.Add("voltage=" + p.Voltage.Value.ToString(CultureInfo.InvariantCulture));
            if (p.VfCurve != null) parts.Add("curve=" + p.VfCurve.Count.ToString(CultureInfo.InvariantCulture) + "pt");
            parts.Add("fan=" + p.FanMode.ToString().ToLowerInvariant() + (p.FanMode == GpuFanMode.Fixed ? ":" + p.FanFixed.ToString(CultureInfo.InvariantCulture) : ""));
            return string.Join(" ", parts.ToArray());
        }
    }
}
