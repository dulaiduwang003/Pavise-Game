using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Threading;

namespace PaviseApp
{
    internal static partial class GpuOverclock
    {
        internal const string ReceiptKey = "GpuOcReceiptV1";
        internal const string ActiveKey = "GpuOcActiveV1";
        internal const string StartupKey = "GpuOcStartupV1";
        internal const string CurrentKey = "GpuOcCurrentV1";
        internal const string SlotKey = "GpuOcSlotV1";
        internal const string SuspendKey = "GpuOcSuspendV1";
        internal const string SlotPrefix = "GpuOcProfileV1_";
        internal const string SlotNamePrefix = "GpuOcSlotNameV1_";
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
                ClearPriorityNotice();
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

        internal static string Status
        {
            get
            {
                lock (sync) return active && !priorityVerified && priorityNotice.Length > 0
                    ? PerformancePolicy.Text("超频设置冲突 · Pavise 优先", "Tuning conflict · Pavise priority")
                    : PerformancePolicy.Text(statusZh, statusEn);
            }
        }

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

        // Saving a draft selects a slot, but only an exact match with the verified
        // profile on this GPU can be shown as currently applied.
        internal static int AppliedSlot
        {
            get
            {
                lock (sync)
                {
                    if (!active || applied == null) return 0;
                    int selected = ActiveSlot, match = 0;
                    for (int i = 1; i <= SlotCount; i++)
                    {
                        GpuOcProfile stored = Slot(i);
                        if (stored == null || !stored.Matches(caps) || !stored.SameAs(applied)) continue;
                        if (i == selected) return i;
                        if (match == 0) match = i;
                    }
                    return match;
                }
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
            bool occupied;
            return ReadSlot(slot, out occupied);
        }

        // Malformed settings and read failures are never eligible for auto-allocation.
        internal static GpuOcProfile ReadSlot(int slot, out bool occupied)
        {
            occupied = true;
            if (slot < 1 || slot > SlotCount) return null;
            string encoded;
            if (!Settings.TryLoadStr(SlotPrefix + slot.ToString(CultureInfo.InvariantCulture), out encoded)) return null;
            occupied = !string.IsNullOrEmpty(encoded);
            GpuOcProfile profile;
            return occupied && GpuOcProfile.TryDecode(encoded, out profile) ? profile : null;
        }

        internal static bool IsSlotFree(int slot)
        {
            bool occupied;
            ReadSlot(slot, out occupied);
            return !occupied;
        }

        internal static int FirstFreeSlot()
        {
            for (int i = 1; i <= SlotCount; i++)
                if (IsSlotFree(i)) return i;
            return 0;
        }

        internal static string SlotName(int slot)
        {
            string name = Settings.LoadStr(SlotNamePrefix + slot.ToString(CultureInfo.InvariantCulture), "").Trim();
            return name.Length == 0 ? Lang.Text("配置档 ", "Profile ") + slot : name;
        }

        internal static string NormalizeSlotName(string name)
        {
            string text = (name ?? "").Trim();
            if (text.Length < 1 || text.Length > 16) return null;
            foreach (char c in text)
                if (char.IsControl(c)) return null;
            return text;
        }

        internal static bool RenameSlot(int slot, string name)
        {
            name = NormalizeSlotName(name);
            if (name == null || slot < 1 || slot > SlotCount) return false;
            lock (sync)
                return !stopping && Slot(slot) != null
                    && Settings.SaveStr(SlotNamePrefix + slot.ToString(CultureInfo.InvariantCulture), name);
        }

        internal static bool SaveSlot(int slot, GpuOcProfile profile, bool requireEmpty = false, string name = null)
        {
            if (slot < 1 || slot > SlotCount || profile == null) return false;
            if (name != null && (name = NormalizeSlotName(name)) == null) return false;
            lock (sync)
            {
                if (stopping || profile.Bound && !profile.Matches(caps)) return false;
                string index = slot.ToString(CultureInfo.InvariantCulture);
                string profileKey = SlotPrefix + index, nameKey = SlotNamePrefix + index;
                string original, oldName = "";
                if (!Settings.TryLoadStr(profileKey, out original)
                    || requireEmpty && original.Length != 0
                    || name != null && !Settings.TryLoadStr(nameKey, out oldName)) return false;
                var saved = profile.Clone();
                if (caps != null) saved.BindTo(caps);
                if (!Settings.SaveStr(profileKey, saved.Encode())) return false;
                if ((name == null || Settings.SaveStr(nameKey, name)) && Settings.SaveStr(SlotKey, index)) return true;
                if (name != null) Settings.SaveStr(nameKey, oldName);
                Settings.SaveStr(profileKey, original);
                return false;
            }
        }

        internal static bool ClearSlot(int slot)
        {
            if (slot < 1 || slot > SlotCount) return false;
            lock (sync)
            {
                string index = slot.ToString(CultureInfo.InvariantCulture);
                if (!Settings.SaveStr(SlotPrefix + index, "")) return false;
                if (ActiveSlot == slot && !Settings.SaveStr(SlotKey, "")) return false;
                return Settings.SaveStr(SlotNamePrefix + index, "");
            }
        }

        internal static bool OwnsLegacySetting(bool power)
        {
            GpuOcReceipt receipt;
            return !LoadReceipt(out receipt) || receipt != null && (power ? receipt.Power != null :
                receipt.LockApplied || receipt.MinimumCore != null || receipt.Core != null || receipt.CurveApplied != null);
        }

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
                ClearPriorityNotice();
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

        internal static bool ApplyDraft(GpuOcProfile profile, bool keepLivePower, out string reason)
        {
            return Apply(profile, true, out reason, null, keepLivePower);
        }

        internal static bool EditActive(Action<GpuOcProfile> edit, out string reason)
        {
            return Apply(null, true, out reason, edit);
        }

        private static bool Apply(GpuOcProfile profile, bool user, out string reason, Action<GpuOcProfile> edit = null,
            bool keepLivePower = false)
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
                if (keepLivePower)
                {
                    wanted = wanted.Clone();
                    wanted.PowerPercent = active ? applied.PowerPercent : null;
                }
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
                WriteProgress progress = WriteProgress.None;
                try
                {
                    if (!user && (active || HasResidue || SuspendReason.Length > 0 || !Settings.Load(ActiveKey, false)))
                    {
                        reason = PerformancePolicy.Text("超频状态已变化，取消自动应用", "Overclocking state changed. Automatic apply cancelled.");
                        return false;
                    }
                    ok = ApplyLocked(wanted, user, ref progress, out reason);
                }
                catch (Exception error)
                {
                    reason = PerformancePolicy.Text("显卡驱动调用失败 ", "GPU driver call failed ") + error.GetType().Name;
                    GpuOcReceipt receipt;
                    if (!LoadReceipt(out receipt) || receipt != null && !RestoreLocked(receipt, "apply-exception", progress == WriteProgress.AwaitingPower)) MarkRestorePending();
                    else { Deactivate(); SetStatus(reason, reason); }
                    ok = false;
                }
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

        // Another tool's curve may sit beyond the editor range. It can still be kept
        // as an original, provided the driver accepts it back (see WriteBackCurve).
        private static bool CanRestoreCurve(int[] offsets)
        {
            return caps.CurveFits(offsets, true);
        }

        private static string CurveName()
        {
            return PerformancePolicy.Text("电压频率曲线", "Voltage-frequency curve");
        }

        // Diagnostics only: the extreme offsets and where they sit on the curve.
        private static string DescribeCurve(int[] offsets)
        {
            if (offsets == null) return "unreadable";
            if (caps.Curve == null || offsets.Length != caps.Curve.Length || offsets.Length == 0)
                return "points " + offsets.Length + "/" + (caps.Curve == null ? 0 : caps.Curve.Length);
            int low = 0, high = 0;
            for (int i = 1; i < offsets.Length; i++)
            {
                if (offsets[i] < offsets[low]) low = i;
                if (offsets[i] > offsets[high]) high = i;
            }
            return string.Format(CultureInfo.InvariantCulture, "offsets {0} MHz @ {1} mV .. {2} MHz @ {3} mV, range {4}..{5}",
                offsets[low], caps.Curve[low].VoltageMv, offsets[high], caps.Curve[high].VoltageMv, caps.CurveOffsetMin, caps.CurveOffsetMax);
        }

        // Writing the read offsets back is a no-op that proves Reset can restore them.
        private static bool WriteBackCurve(int[] original)
        {
            GpuOcState check;
            return driver.SetCurveOffsets(caps, original) && ReadUntil(null, s => SameInts(s.CurveOffsets, original), out check);
        }

        // Retry reads only. Each attempt must stand on its own, including all originals
        // needed to release the previous profile. Never splice partial snapshots.
        private static bool ReadUntil(GpuOcReceipt.Item power, Predicate<GpuOcState> ready, out GpuOcState state,
            long? priorPower = null)
        {
            state = null;
            long? previous = priorPower;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0) Thread.Sleep(attempt == 1 ? 20 : 60);
                try
                {
                    if (!driver.Read(caps, out state)) state = null;
                }
                catch (Exception error)
                {
                    state = null;
                    Logger.RepeatedInfo("gpu-oc-read", "GPU settings read failed " + error.GetType().Name);
                }
                if (state == null) { previous = null; continue; }
                if (state.HasPower && !caps.ValidPowerRaw(state.PowerRaw)) state.HasPower = false;
                // An unexpected sample must repeat before it can replace an original,
                // release ownership, or trigger a priority write.
                long? sample = state.HasPower ? (long?)state.PowerRaw : null;
                if (sample.HasValue && previous != sample && (power != null ? !power.Owns(sample.Value) : priorPower.HasValue))
                    state.HasPower = false;
                previous = sample;
                if (ready(state)) return true;
            }
            return false;
        }

        private static string MissingOriginal(GpuOcProfile p, GpuOcReceipt r, GpuOcState s)
        {
            if (s == null) return PerformancePolicy.Text("显卡设置", "GPU settings");
            bool amdLock = p != null && p.LockedCore.HasValue && caps.Vendor == GpuOcVendor.Amd;
            if ((p != null && p.PowerPercent.HasValue || r != null && r.Power != null) && !s.HasPower)
                return PerformancePolicy.Text("功耗上限", "Power limit");
            if ((amdLock || p != null && p.Core.HasValue || r != null && r.Core != null) && !s.HasCore)
                return PerformancePolicy.Text("核心频率", "Core clock");
            if ((amdLock || r != null && r.MinimumCore != null) && (!(driver is IGpuNativeTuning) || !s.MinimumCore.HasValue))
                return PerformancePolicy.Text("核心最低频率", "Minimum core clock");
            if ((p != null && p.Mem.HasValue || r != null && r.Mem != null) && !s.HasMem)
                return PerformancePolicy.Text("显存频率", "Memory clock");
            if ((p != null && p.TempLimit.HasValue || r != null && r.Temp != null) && !s.HasTemp)
                return PerformancePolicy.Text("温度上限", "Temperature limit");
            if ((p != null && p.Voltage.HasValue || r != null && r.Voltage != null) && !s.HasVoltage)
                return PerformancePolicy.Text("核心电压", "Core voltage");
            if ((p != null && (p.VfCurve != null || p.Core.HasValue && caps.CurveSupported) || r != null && r.CurveOriginal != null)
                && !CanRestoreCurve(s.CurveOffsets))
                return CurveName();
            bool fan = p != null && p.FanMode != GpuFanMode.Auto;
            if ((fan || r != null && r.FansTouched) && !ValidFans(s)) return PerformancePolicy.Text("风扇", "Fan");
            if (fan && caps.NativeFanCurvePoints > 0 && (!(driver is IGpuNativeTuning) || AdlxOcDriver.PlanFans(p, s, caps.NativeFanCurvePoints) == null)
                || r != null && r.NativeFanOriginal != null && (s.NativeFans == null || s.NativeFans.Length != r.NativeFanOriginal.Length))
                return PerformancePolicy.Text("风扇曲线", "Fan curve");
            return null;
        }

        private static bool ReadOriginals(GpuOcProfile p, GpuOcReceipt receipt, out GpuOcState state, out string reason,
            GpuOcState before = null)
        {
            reason = "";
            long? priorPower = before != null && before.HasPower && p.PowerPercent.HasValue ? (long?)before.PowerRaw : null;
            if (ReadUntil(receipt == null ? null : receipt.Power, s => MissingOriginal(p, receipt, s) == null, out state, priorPower)) return true;
            string field = MissingOriginal(p, receipt, state);
            bool curve = state != null && field == CurveName();
            // A complete read with implausible offsets will not improve on retry.
            if (curve && state.CurveOffsets != null && state.CurveOffsets.Length == caps.Curve.Length)
                reason = PerformancePolicy.Text("电压频率曲线中有超出可恢复范围的偏移，未修改。请在设置它的软件中重置曲线或重启电脑后再应用",
                    "The voltage-frequency curve has offsets beyond the recoverable range. Nothing changed. Reset the curve in the app that set it, or restart Windows, then apply again.");
            else reason = string.Format(PerformancePolicy.Text("{0}暂时无法读取，请重试", "{0} unavailable. Please retry."), field);
            Logger.RepeatedInfo("gpu-oc-original", curve ? reason + " (" + DescribeCurve(state.CurveOffsets) + ")" : reason);
            return false;
        }

        private static void StageArray(ref int[] original, ref int[] appliedValues, out int[] previous, int[] current, int[] target,
            bool keepOriginal)
        {
            previous = null;
            bool owned = SameInts(current, appliedValues);
            if (original == null || !keepOriginal && !owned) original = (int[])current.Clone();
            if (owned && !SameInts(current, target)) previous = appliedValues;
            appliedValues = target;
        }

        private static int[] UniformOffsets(int length, int offset)
        {
            var result = new int[length];
            for (int i = 0; i < length; i++) result[i] = offset;
            return result;
        }

        private enum WriteProgress { None, AwaitingPower, Changed }

        private static bool ApplyLocked(GpuOcProfile requested, bool user, ref WriteProgress progress, out string reason)
        {
            LegacyRestoreBlocked = false;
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
            if (!caps.AcceptsPower(requested.PowerPercent))
            {
                reason = caps.PowerLimitReadOnly
                    ? PerformancePolicy.Text("当前驱动只支持查看功耗上限，未修改显卡设置", "The power limit is read-only with this driver. GPU settings were not changed.")
                    : PerformancePolicy.Text("当前显卡不支持此功耗上限，请重新选择", "Choose a power limit supported by the current GPU.");
                return false;
            }
            GpuOcProfile p = requested.ClampTo(caps);
            p.VfCurve = GpuOcProfile.Rebase(p.VfCurve, caps);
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
            // Applying an empty slot also releases the old profile. Preflight that
            // transition before allowing Reset to make a partial recovery.
            if (p.IsEmpty && receipt == null) return ResetLocked(out reason);
            if (!ReadOriginals(p, receipt, out state, out reason)) return false;
            if (p.IsEmpty) return ResetLocked(out reason, receipt, state);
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
            bool recovered;
            if (!RestoreLegacyGpu(user, out recovered))
            {
                LegacyRestoreBlocked = true;
                string detail = LaboratoryGpu.PendingDetail;
                reason = PerformancePolicy.Text("旧版显卡设置未恢复，未修改", "Previous GPU settings could not be restored")
                    + (string.IsNullOrEmpty(detail) ? "" : PerformancePolicy.Text("（", " (") + detail + PerformancePolicy.Text("）", ")"));
                SetStatus(reason, reason);
                return false;
            }
            LegacyRestoreBlocked = false;
            // Recheck an initial power/clock baseline and any values changed by actual migration.
            bool newLimit = p.PowerPercent.HasValue && (receipt == null || receipt.Power == null);
            bool newLock = p.LockedCore.HasValue && (receipt == null || !receipt.LockApplied);
            if ((recovered || newLimit || newLock) && !ReadOriginals(p, receipt, out state, out reason, state)) return false;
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
            if (drop.Count > 0 && !ReadOriginals(p, receipt, out state, out reason, state))
            {
                if (receipt.IsEmpty) { Deactivate(); SetStatus(reason, reason); }
                else MarkRestorePending();
                return false;
            }
            // A curve another tool left beyond the editor range, such as points under a
            // flattened undervolt, becomes the original only once the driver takes it back.
            if ((p.VfCurve != null || p.Core.HasValue && caps.CurveSupported) && receipt.CurveOriginal == null
                && !caps.CurveFits(state.CurveOffsets, false) && !WriteBackCurve(state.CurveOffsets))
            {
                reason = PerformancePolicy.Text("驱动不接受写回当前的电压频率曲线，无法保证恢复，已停止应用。请在设置它的软件中重置曲线或重启电脑后再试",
                    "The driver did not accept the current voltage-frequency curve back, so recovery could not be guaranteed and the apply stopped. Reset the curve in the app that set it, or restart Windows, and try again.");
                Logger.RepeatedInfo("gpu-oc-original", reason + " (" + DescribeCurve(state.CurveOffsets) + ")");
                if (drop.Count > 0)
                {
                    if (receipt.IsEmpty) { Deactivate(); SetStatus(reason, reason); }
                    else MarkRestorePending();
                }
                return false;
            }
            string previousRecord = active && drop.Count == 0 && !recovered
                && !receipt.FansTouched && !receipt.LockApplied && p.FanMode == GpuFanMode.Auto && !p.LockedCore.HasValue
                && TuningMatches(receipt, state) ? receipt.Encode() : null;
            if (p.Voltage.HasValue) receipt.Voltage = GpuOcReceipt.Item.Stage(receipt.Voltage, state.Voltage, p.Voltage.Value);
            if (p.VfCurve != null || p.Core.HasValue && caps.CurveSupported)
            {
                // A global core offset can overwrite an existing per-voltage curve.
                int[] target = p.VfCurve != null ? GpuOcProfile.ExpandCurve(p.VfCurve, caps.Curve)
                    : UniformOffsets(caps.Curve.Length, p.Core.Value);
                if (p.Core.HasValue && receipt.Core != null && state.Core == p.Core && receipt.Core.Applied == state.Core
                    && SameInts(state.CurveOffsets, receipt.CurveApplied))
                    target = receipt.CurveApplied;
                StageArray(ref receipt.CurveOriginal, ref receipt.CurveApplied, out receipt.CurvePrevious, state.CurveOffsets, target, true);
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
                    state.NativeFans, AdlxOcDriver.PlanFans(p, state, caps.NativeFanCurvePoints), false);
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
            int fanSpeed = fanTemp >= 0 ? GpuOcProfile.CurveSpeed(p.FanCurve, fanTemp) : p.FanMode == GpuFanMode.Fixed ? p.FanFixed : -1;
            var failed = new List<string>();
            string rejected = WriteTargets(p, receipt, state, fanSpeed, ref progress);
            bool adjustedCurve = false;
            if (rejected != null) failed.Add(rejected);
            else
            {
                GpuOcState check;
                if (!ReadUntil(null, s => TuningMatches(receipt, s)
                    && (fanSpeed < 0 || caps.NativeFanCurvePoints > 0 || FansMatch(s))
                    && (receipt.NativeFanApplied == null || SameInts(s.NativeFans, receipt.NativeFanApplied)), out check))
                    adjustedCurve = CheckReadback(receipt, state, check, fanSpeed, failed);
            }
            if (failed.Count == 0 && (receipt.CommitTargets() || adjustedCurve) && !SaveReceipt(receipt))
                failed.Add(PerformancePolicy.Text("保存恢复记录", "saving recovery record"));
            if (failed.Count == 0 && user && !Settings.SaveStr(CurrentKey, p.Encode()))
                failed.Add(PerformancePolicy.Text("保存配置", "saving profile"));
            if (failed.Count > 0)
            {
                reason = PerformancePolicy.Text("驱动拒绝或核验失败：", "Driver rejected the change or verification failed: ") + string.Join(PerformancePolicy.Text("、", ", "), failed.ToArray());
                if (rejected != null && progress == WriteProgress.None && previousRecord != null
                    && PreviousProfileIntact(receipt, state))
                {
                    GpuOcReceipt previous;
                    if (!GpuOcReceipt.TryDecode(previousRecord, out previous) || !SaveReceipt(previous))
                    {
                        MarkRestorePending();
                        reason = Status;
                    }
                    Logger.RepeatedInfo("gpu-oc-switch", reason);
                    return false;
                }
                bool restored = RestoreLocked(receipt, "apply-failed", progress == WriteProgress.AwaitingPower);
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
            ClearPriorityNotice();
            lastFanTemp = fanTemp;
            lastFanSpeed = fanSpeed;
            fanFailures = 0;
            nextFan = NowMs + FanIntervalMs;
            active = true;
            Settings.Save(ActiveKey, true);
            nextVerify = NowMs + VerificationDelay;
            SetStatus("已生效", "Applied");
            Logger.Info("显卡超频已生效：" + Describe(p), "GPU overclock applied: " + Describe(p));
            reason = "";
            return true;
        }

        // A rejected first change can leave the previous profile completely intact.
        // Check every affected value, including additions to the previous profile.
        private static bool PreviousProfileIntact(GpuOcReceipt r, GpuOcState before)
        {
            GpuOcState check;
            return ReadUntil(null, s => ReadableTuning(r, s)
                && (r.Power == null || s.PowerRaw == before.PowerRaw)
                && (r.Temp == null || s.TempLimit == before.TempLimit)
                && (r.Core == null || s.Core == before.Core)
                && (r.Mem == null || s.Mem == before.Mem)
                && (r.Voltage == null || s.Voltage == before.Voltage)
                && (r.CurveApplied == null || SameInts(s.CurveOffsets, before.CurveOffsets)), out check);
        }

        private static bool ConfirmPower(long target)
        {
            GpuOcState confirmed;
            return ReadUntil(null, s => s.HasPower && s.PowerRaw == target, out confirmed);
        }

        // Verify a changed power limit before any dependent tuning. Keep a final
        // full-profile check because the remaining setters can affect each other.
        private static string WriteTargets(GpuOcProfile p, GpuOcReceipt r, GpuOcState state, int fanSpeed, ref WriteProgress progress)
        {
            if (r.Power != null && state.PowerRaw != r.Power.Applied)
            {
                progress = WriteProgress.AwaitingPower;
                if (!driver.SetPowerRaw(caps, r.Power.Applied))
                {
                    progress = WriteProgress.None;
                    return PerformancePolicy.Text("功耗上限", "power limit");
                }
                if (!ConfirmPower(r.Power.Applied))
                    return PerformancePolicy.Text("功耗上限核验", "power limit check");
                progress = WriteProgress.Changed;
            }
            if (r.Temp != null && state.TempLimit != r.Temp.Applied)
            {
                if (!driver.SetTempLimit(caps, (int)r.Temp.Applied)) return PerformancePolicy.Text("温度上限", "temperature limit");
                progress = WriteProgress.Changed;
            }
            if (r.Voltage != null && state.Voltage != r.Voltage.Applied)
            {
                if (!driver.SetVoltage(caps, (int)r.Voltage.Applied)) return PerformancePolicy.Text("核心电压", "core voltage");
                progress = WriteProgress.Changed;
            }
            bool curveChanged = r.CurveApplied != null && !SameInts(state.CurveOffsets, r.CurveApplied);
            if (r.Core != null && r.MinimumCore == null && (state.Core != r.Core.Applied || curveChanged))
            {
                if (!driver.SetCore(caps, (int)r.Core.Applied)) return PerformancePolicy.Text("核心频率", "core clock");
                progress = WriteProgress.Changed;
            }
            if (p.LockedCore.HasValue)
            {
                if (!driver.SetLockedCore(caps, p.LockedCore.Value)) return PerformancePolicy.Text("锁定频率", "locked clock");
                progress = WriteProgress.Changed;
            }
            if (r.Mem != null && state.Mem != r.Mem.Applied)
            {
                if (!driver.SetMem(caps, (int)r.Mem.Applied)) return PerformancePolicy.Text("显存频率", "memory clock");
                progress = WriteProgress.Changed;
            }
            if (p.VfCurve != null && (r.CurveApplied == null || curveChanged))
            {
                if (r.CurveApplied == null || !caps.CurveFits(r.CurveApplied, false) || !driver.SetCurveOffsets(caps, r.CurveApplied))
                    return PerformancePolicy.Text("电压频率曲线", "voltage-frequency curve");
                progress = WriteProgress.Changed;
            }
            if (fanSpeed >= 0 && caps.NativeFanCurvePoints == 0 && !SetAllFans(fanSpeed))
                return PerformancePolicy.Text("风扇转速", "fan speed");
            if (r.NativeFanApplied != null && !((IGpuNativeTuning)driver).SetNativeFans(caps, r.NativeFanApplied))
                return PerformancePolicy.Text("风扇曲线", "fan curve");
            return null;
        }
        // Diagnose only the final snapshot. Some drivers leave the V/F table unchanged
        // when applying a global offset, so retain its exact verified contents.
        private static bool CheckReadback(GpuOcReceipt r, GpuOcState before, GpuOcState check, int fanSpeed, List<string> failed)
        {
            if (check == null) { failed.Add(PerformancePolicy.Text("回读", "read-back")); return false; }
            if (fanSpeed >= 0 && caps.NativeFanCurvePoints == 0 && !FansMatch(check))
                failed.Add(PerformancePolicy.Text("风扇转速核验", "fan speed check"));
            if (r.NativeFanApplied != null && !SameInts(check.NativeFans, r.NativeFanApplied))
                failed.Add(PerformancePolicy.Text("风扇曲线核验", "fan curve check"));
            if (r.MinimumCore != null && check.MinimumCore != r.MinimumCore.Applied)
                failed.Add(PerformancePolicy.Text("核心最低频率核验", "minimum clock check"));
            if (r.Core != null && (!check.HasCore || check.Core != r.Core.Applied)) failed.Add(PerformancePolicy.Text("核心频率核验", "core clock check"));
            if (r.Mem != null && (!check.HasMem || check.Mem != r.Mem.Applied)) failed.Add(PerformancePolicy.Text("显存频率核验", "memory clock check"));
            if (r.Power != null && (!check.HasPower || check.PowerRaw != r.Power.Applied)) failed.Add(PerformancePolicy.Text("功耗上限核验", "power limit check"));
            if (r.Temp != null && (!check.HasTemp || check.TempLimit != r.Temp.Applied)) failed.Add(PerformancePolicy.Text("温度上限核验", "temperature limit check"));
            if (r.Voltage != null && (!check.HasVoltage || check.Voltage != r.Voltage.Applied)) failed.Add(PerformancePolicy.Text("核心电压核验", "core voltage check"));
            if (r.CurveApplied != null && !SameInts(check.CurveOffsets, r.CurveApplied))
            {
                if (r.Core != null && SameInts(check.CurveOffsets, before.CurveOffsets))
                {
                    r.CurveApplied = (int[])check.CurveOffsets.Clone();
                    return true;
                }
                failed.Add(PerformancePolicy.Text("电压频率曲线核验", "voltage-frequency curve check"));
            }
            return false;
        }

        // 用户主动应用时每次都实际重试 开机自动应用仍走自动恢复的退避和次数限制
        private static bool RestoreLegacyGpu(bool user, out bool recovered)
        {
            recovered = false;
            try
            {
                if (!LaboratoryGpu.HasResidue) return true;
                recovered = user ? LaboratoryGpu.RestoreManually() : LaboratoryGpu.Restore();
                return recovered;
            }
            catch { return false; }
        }

        // 最近一次应用因旧版显卡设置未恢复而失败 界面据此提供放弃旧记录的出口
        internal static volatile bool LegacyRestoreBlocked;

        // 用户确认后放弃旧版恢复记录 只清记录不写显卡
        internal static bool AbandonLegacyGpu(out string reason)
        {
            bool ok;
            lock (sync)
            {
                ok = LaboratoryGpu.Abandon();
                if (ok) LegacyRestoreBlocked = false;
            }
            reason = ok ? "" : PerformancePolicy.Text("旧记录清除失败，请稍后重试", "Could not clear the previous record. Try again later.");
            Notify();
            return ok;
        }

        internal static bool Reset(out string reason)
        {
            bool ok;
            lock (sync) ok = ResetLocked(out reason);
            Notify();
            return ok;
        }

        // The probe takes stock as reported frequency minus offset. Under another tool's
        // flattened curve that is only an upper bound, so read the stock curve once at
        // zero offsets, then write the previous curve back.
        internal static bool CalibrateCurve(out string reason)
        {
            bool ok;
            lock (sync) ok = CalibrateCurveLocked(out reason);
            Notify();
            return ok;
        }

        private static bool CalibrateCurveLocked(out string reason)
        {
            if (!EnsureCaps(out reason)) return false;
            reason = PerformancePolicy.Text("没能读取出厂曲线。图中部分点的出厂频率是上限，实际频率不会更高；在设置曲线的软件中重置曲线或重启电脑后可读到准确值",
                "The stock curve could not be read. Some stock frequencies shown are upper bounds; actual clocks will not be higher. Reset the curve in the app that set it, or restart Windows, to read exact values.");
            var reader = driver as IGpuCurveBase;
            if (!caps.CurveSupported || reader == null) return CalibrationFailed("unsupported");
            if (!caps.CurveBaseUncertain) { reason = ""; return true; }
            GpuOcReceipt receipt;
            if (stopping || fanReleasePending || SuspendReason.Length != 0 || !LoadReceipt(out receipt)
                || active && receipt == null || receipt != null && !receipt.Matches(caps)) return CalibrationFailed("busy");
            // A global offset shares the table and a lock may cap it. Leave both alone.
            if (receipt != null && (receipt.Core != null || receipt.MinimumCore != null || receipt.LockApplied))
                return CalibrationFailed("core offset or lock active");
            bool owned = receipt != null && receipt.CurveOriginal != null;
            GpuOcState state;
            if (!ReadUntil(null, s => CanRestoreCurve(s.CurveOffsets), out state)) return CalibrationFailed("curve unreadable");
            int[] current = state.CurveOffsets, zeros = new int[state.CurveOffsets.Length];
            GpuVfPoint[] stock = null;
            if (SameInts(current, zeros))
                return ReadStock(reader, out stock) ? AdoptStock(stock, out reason) : CalibrationFailed("stock read at zero offsets");
            if (owned && !SameInts(current, receipt.CurveApplied)) return CalibrationFailed("curve changed by another writer");
            if (!owned && !caps.CurveFits(current, false) && !WriteBackCurve(current)) return CalibrationFailed("write-back refused");
            // Keep a recovery record so a crash at zero offsets still restores the curve.
            GpuOcReceipt r = receipt ?? new GpuOcReceipt { Vendor = caps.Vendor, DeviceId = caps.DeviceId };
            int[] previous = r.CurvePrevious;
            if (owned) r.CurvePrevious = zeros;
            else { r.CurveOriginal = (int[])current.Clone(); r.CurveApplied = zeros; r.CurvePrevious = null; }
            if (!SaveReceipt(r)) return CalibrationFailed("recovery record not saved");
            bool read = driver.SetCurveOffsets(caps, zeros) && ReadStock(reader, out stock);
            GpuOcState check;
            if (!driver.SetCurveOffsets(caps, current) || !ReadUntil(null, s => SameInts(s.CurveOffsets, current), out check))
            {
                CalibrationFailed("previous curve not written back");
                MarkRestorePending();
                reason = Status;
                return false;
            }
            if (owned) r.CurvePrevious = previous;
            else r.CurveOriginal = r.CurveApplied = r.CurvePrevious = null;
            // A stale record only names the curve that is in place again, so Reset leaves it.
            if (!SaveReceipt(r)) Logger.RepeatedInfo("gpu-oc-calibrate", "Recovery record kept after the stock curve read");
            return read ? AdoptStock(stock, out reason) : CalibrationFailed("stock read");
        }

        private static bool CalibrationFailed(string cause)
        {
            Logger.RepeatedInfo("gpu-oc-calibrate", "Stock V/F curve not read: " + cause);
            return false;
        }

        // Requires every offset at zero, so no point can be held up by a lower one.
        private static bool ReadStock(IGpuCurveBase reader, out GpuVfPoint[] stock)
        {
            stock = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                if (attempt > 0) Thread.Sleep(attempt == 1 ? 20 : 60);
                GpuVfPoint[] points;
                int[] offsets;
                try { if (!reader.ReadCurveBase(caps, out points, out offsets)) continue; }
                catch (Exception error)
                {
                    Logger.RepeatedInfo("gpu-oc-calibrate", "Stock V/F curve read failed " + error.GetType().Name);
                    continue;
                }
                if (points == null || offsets == null || points.Length != caps.Curve.Length || !SameInts(offsets, new int[offsets.Length])) continue;
                bool valid = true;
                for (int i = 0; i < points.Length && valid; i++)
                    valid = points[i].VoltageMv == caps.Curve[i].VoltageMv && points[i].FreqMHz > 0;
                if (valid) { stock = points; return true; }
            }
            return false;
        }

        private static bool AdoptStock(GpuVfPoint[] stock, out string reason)
        {
            caps.Curve = stock;
            caps.CurveBaseUncertain = false;
            reason = "";
            Logger.Info("已读取出厂电压频率曲线", "Stock voltage-frequency curve read");
            return true;
        }

        private static void Deactivate()
        {
            active = false;
            applied = null;
            ClearPriorityNotice();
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

        private static bool ResetLocked(out string reason, GpuOcReceipt receipt = null, GpuOcState preflight = null)
        {
            reason = "";
            if ((receipt == null && !LoadReceipt(out receipt)) || (active && receipt == null)
                || (receipt != null && !RestoreLocked(receipt, "reset", false, preflight)))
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

        private static bool RestoreLocked(GpuOcReceipt receipt, string phase, bool awaitingPower = false, GpuOcState preflight = null)
        {
            if (receipt == null) return true;
            try
            {
                if (!receipt.Matches(caps))
                {
                    preflight = null;
                    string ignored;
                    driver = null; caps = null;
                    if (!EnsureCaps(out ignored) || !receipt.Matches(caps))
                    {
                        Logger.Warn("显卡超频恢复时未找到原显卡，保留恢复记录", "Original GPU unavailable. Recovery record retained.");
                        return false;
                    }
                }
                GpuOcState state = preflight;
                // Restore independent readable settings even when one field remains
                // unavailable. Its receipt must survive for the next recovery.
                if (state == null) ReadUntil(receipt.Power, s => MissingOriginal(null, receipt, s) == null, out state);
                if (state == null)
                {
                    LogUnrestored(new List<string> { PerformancePolicy.Text("显卡设置无法读取", "GPU settings unreadable") });
                    return false;
                }
                // After a setter reports success, even repeated echoes of the old
                // value cannot prove that a delayed write will never land.
                if ((awaitingPower || phase == "exit" && SuspendReason == "restore-pending")
                    && receipt.Power != null && state.PowerRaw != receipt.Power.Applied) state.HasPower = false;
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
            Func<long, bool> write, string name, List<KeyValuePair<string, Func<GpuOcState, bool>>> verify)
        {
            if (item == null) return true;
            long? value = read(state);
            if (!value.HasValue) return false;
            long original = item.Original;
            if (item.Owns(value.Value) && value.Value != original)
            {
                if (!write(original)) return false;
                verify.Add(new KeyValuePair<string, Func<GpuOcState, bool>>(name, s => read(s) == original));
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
                    if (!driver.SetCore(caps, (int)core.Original) || !ReadUntil(null,
                        s => s.HasCore && s.Core == core.Original && s.CurveOffsets != null && s.CurveOffsets.Length == original.Length, out state)) return false;
                }
                if (!SameInts(state.CurveOffsets, original))
                {
                    if (!driver.SetCurveOffsets(caps, original) || !ReadUntil(null, s => SameInts(s.CurveOffsets, original)
                        && (core == null || s.HasCore && s.Core == core.Original), out state)) return false;
                }
            }
            receipt.Core = null;
            receipt.CurveOriginal = receipt.CurveApplied = receipt.CurvePrevious = null;
            return true;
        }

        private static bool RestoreMinimumCore(GpuOcReceipt receipt, GpuOcState state,
            List<KeyValuePair<string, Func<GpuOcState, bool>>> verify)
        {
            var native = driver as IGpuNativeTuning;
            if (native == null || !state.HasCore || !state.MinimumCore.HasValue) return false;
            // Raise the upper bound first if the original minimum exceeds the locked frequency.
            if (receipt.MinimumCore.Original > state.Core && !RestoreValue(ref receipt.Core, state,
                s => s.HasCore ? (long?)s.Core : null, v => driver.SetCore(caps, (int)v), LockName(), verify)) return false;
            return RestoreValue(ref receipt.MinimumCore, state, s => s.MinimumCore,
                v => native.SetMinimumCore(caps, (int)v), LockName(), verify);
        }

        private static bool RestoreItemsLocked(GpuOcReceipt receipt, List<string> items, GpuOcState state)
        {
            var failed = new List<string>();
            var verify = new List<KeyValuePair<string, Func<GpuOcState, bool>>>();
            if (items.Contains("mem") && !RestoreValue(ref receipt.Mem, state, s => s.HasMem ? (long?)s.Mem : null,
                v => driver.SetMem(caps, (int)v), ChangedNames(TuningChange.Mem), verify)) failed.Add(ChangedNames(TuningChange.Mem));
            if (items.Contains("curve") && receipt.CurveOriginal != null && !RestoreCurve(receipt, state)) failed.Add(CurveName());
            if (items.Contains("voltage") && !RestoreValue(ref receipt.Voltage, state, s => s.HasVoltage ? (long?)s.Voltage : null,
                v => driver.SetVoltage(caps, (int)v), ChangedNames(TuningChange.Voltage), verify)) failed.Add(ChangedNames(TuningChange.Voltage));
            if (items.Contains("lock") && receipt.LockApplied)
            {
                if (receipt.MinimumCore != null ? RestoreMinimumCore(receipt, state, verify) : ReleaseLock()) receipt.LockApplied = false;
                else failed.Add(LockName());
            }
            if (items.Contains("core") && receipt.CurveOriginal == null && receipt.MinimumCore == null
                && !RestoreValue(ref receipt.Core, state, s => s.HasCore ? (long?)s.Core : null,
                    v => driver.SetCore(caps, (int)v), ChangedNames(TuningChange.Core), verify)) failed.Add(ChangedNames(TuningChange.Core));
            if (items.Contains("temp") && !RestoreValue(ref receipt.Temp, state, s => s.HasTemp ? (long?)s.TempLimit : null,
                v => driver.SetTempLimit(caps, (int)v), ChangedNames(TuningChange.Temp), verify)) failed.Add(ChangedNames(TuningChange.Temp));
            if (items.Contains("power") && !RestoreValue(ref receipt.Power, state, s => s.HasPower ? (long?)s.PowerRaw : null,
                v => driver.SetPowerRaw(caps, v), ChangedNames(TuningChange.Power), verify)) failed.Add(ChangedNames(TuningChange.Power));
            if (items.Contains("fan") && receipt.FansTouched)
            {
                if (RestoreFans(receipt, state, fanReleasePending)) receipt.ForgetFanTargets();
                else failed.Add(PerformancePolicy.Text("风扇", "Fan"));
            }
            if (verify.Count != 0)
            {
                GpuOcState check;
                if (!ReadUntil(null, s => verify.TrueForAll(item => item.Value(s)), out check))
                {
                    foreach (var item in verify)
                        if ((check == null || !item.Value(check)) && !failed.Contains(item.Key)) failed.Add(item.Key);
                    LogUnrestored(failed);
                    return false;
                }
            }
            if (!SaveReceipt(receipt))
            {
                failed.Add(PerformancePolicy.Text("恢复记录", "Recovery record"));
                LogUnrestored(failed);
                return false;
            }
            if (!receipt.FansTouched) ForgetFans();
            if (failed.Count == 0) return true;
            LogUnrestored(failed);
            return false;
        }

        private static bool ReleaseLock()
        {
            return caps.LockUnavailable || driver.ResetLockedCore(caps) || caps.LockUnavailable;
        }

        private static string LockName()
        {
            return PerformancePolicy.Text("锁定频率", "Clock lock");
        }

        private static void LogUnrestored(List<string> names)
        {
            string list = string.Join(PerformancePolicy.Text("、", ", "), names.ToArray());
            Logger.Warn("显卡超频未恢复的项目：" + list, "GPU settings not restored: " + list);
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
                return native.SetNativeFans(caps, receipt.NativeFanOriginal)
                    && ReadUntil(null, s => SameInts(s.NativeFans, receipt.NativeFanOriginal), out confirmed);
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
            return ReadUntil(null, s => RestoredFansMatch(receipt, s, written, automatic), out check) && ok;
        }

        private static bool RestoredFansMatch(GpuOcReceipt receipt, GpuOcState check, int written, bool automatic)
        {
            if (!ValidFans(check)) return false;
            for (int i = 0; i < caps.FanCount; i++)
            {
                if ((written & (1 << i)) == 0) continue;
                bool manual = !automatic && receipt.FanManual[i];
                if (check.FanManual[i] != manual || manual && check.FanTarget[i] != receipt.FanTarget[i]) return false;
            }
            return true;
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
                    nextVerify = now + VerificationDelay;
                    try { bool readable; changed |= VerifyLocked(out readable, true); }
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

        private static bool VerifyLocked(out bool readable, bool periodic = false)
        {
            readable = false;
            GpuOcReceipt receipt;
            GpuOcState state;
            if (!LoadReceipt(out receipt) || receipt == null || !receipt.Matches(caps)) return false;
            if (!ReadUntil(receipt.Power, s => ReadableTuning(receipt, s), out state) && state == null) return false;
            bool tuningReadable = ReadableTuning(receipt, state);
            readable = tuningReadable && (!receipt.FansTouched || ValidFans(state)) && (receipt.NativeFanApplied == null
                    || state.NativeFans != null && state.NativeFans.Length == receipt.NativeFanApplied.Length);
            // Every active, verifiable tuning target has priority. Fan control still
            // yields independently when a different controller takes over.
            bool noticeChanged = periodic && PriorityActive
                && CheckPriority(receipt, state, ChangedTuning(receipt, state), tuningReadable);
            if (receipt.NativeFanApplied != null && state.NativeFans != null && state.NativeFans.Length == receipt.NativeFanApplied.Length
                && !SameInts(state.NativeFans, receipt.NativeFanApplied))
            {
                receipt.ForgetFanTargets();
                if (!SaveReceipt(receipt)) { MarkRestorePending(); return true; }
                applied.FanMode = GpuFanMode.Auto;
                SaveRemainingProfile();
                SetStatus("其他程序已接管风扇，已停止调速", "External control detected. Pavise yielded the fans.");
                Logger.Warn(statusZh, statusEn);
                if (receipt.IsEmpty) Deactivate();
                return true;
            }
            bool release = receipt.FansTouched && applied.FanMode != GpuFanMode.Auto && caps.NativeFanCurvePoints == 0
                && ValidFans(state) && !FansMatch(state);
            return (release && ReleaseFans(state, false)) || noticeChanged;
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
