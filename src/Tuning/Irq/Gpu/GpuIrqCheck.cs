using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Threading;

namespace PaviseApp
{
    internal static class GpuIrqCheck
    {
        internal const int CheckSeconds = 120;

        internal const long MinEvents = 300L;

        internal const double SlowP99Us = 500.0;

        internal const int SlowLimit = 5;

        internal const string StateKey = "GpuIrqCheckV1";

        internal const string SlowKey = "GpuIrqSlowV1";

        internal const string FuseKey = "GpuIrqFuseV1";

        private const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";

        private static readonly object lk = new object();

        private static readonly IrqAffinityEngine engine = new IrqAffinityEngine("GpuIrqAutoOn", "GpuIrqAuto_", "GPU IRQ ");

        internal static bool OwnsOrUnknown(string id)
        {
            List<string> ids;
            return !engine.TryTouchedDevices(out ids) || ids.Exists(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        }

        public static bool HasResidue
        {
            get
            {
                return engine.HasResidue;
            }
        }

        internal static string MaskText(ulong mask)
        {
            return InterruptCpuSet.FormatMask(mask);
        }

        public static GpuIrqState LoadState()
        {
            return GpuIrqState.Parse(Settings.LoadStr("GpuIrqCheckV1", ""));
        }

        public static bool AwaitingReboot(GpuIrqState state)
        {
            if (state != null && state.Phase == GpuIrqPhase.Pending)
            {
                return RebootState(state.DeviceId) != IrqRebootState.Rebooted;
            }
            return false;
        }

        internal static ulong WholeCores(ulong mask, ulong[] physical)
        {
            if (mask == 0 || physical == null)
            {
                return 0uL;
            }
            ulong wholeCoresResult = 0uL;
            foreach (ulong numericValueEntry in physical)
            {
                if ((numericValueEntry & mask) != 0)
                {
                    wholeCoresResult |= numericValueEntry;
                }
            }
            return wholeCoresResult;
        }

        internal static ulong GameRegion(AutoCorePlan plan, ulong all, ulong[] physical)
        {
            if (plan == null || !plan.Available || all == 0)
            {
                return 0uL;
            }
            ulong exclusiveMask = plan.Exclusive & all;
            if (exclusiveMask == 0 || exclusiveMask == all)
            {
                return 0uL;
            }
            ulong wholeCoresMask = WholeCores(exclusiveMask, physical) & all;
            if (wholeCoresMask != all)
            {
                return wholeCoresMask;
            }
            return 0uL;
        }

        internal static ulong TargetFor(ulong region, ulong all, ulong perf, bool hybrid)
        {
            if (region == 0)
            {
                return 0uL;
            }
            ulong allMask = all & ~region;
            if (hybrid && perf != 0)
            {
                allMask &= perf;
            }
            return allMask;
        }

        internal static GpuIrqOutcome Evaluate(GpuIrqSample gpu, ulong region, ulong target, out string reason)
        {
            reason = "";
            if (gpu == null || gpu.Events < MinEvents || !gpu.HasProcessorEvidence)
            {
                return GpuIrqOutcome.NoEvidence;
            }
            if (gpu.SeenBeyondMask)
            {
                reason = "irq.exact.unsupported";
                return GpuIrqOutcome.Skipped;
            }
            if (region == 0)
            {
                return GpuIrqOutcome.NoRegion;
            }
            if ((gpu.Seen & region) == 0)
            {
                return GpuIrqOutcome.Clear;
            }
            if (target == 0)
            {
                return GpuIrqOutcome.NoTarget;
            }
            if (!gpu.ConfigurationKnown)
            {
                reason = "irqcheck.reason.config";
                return GpuIrqOutcome.Skipped;
            }
            if (gpu.MultiMessage)
            {
                reason = "irqcheck.reason.multimessage";
                return GpuIrqOutcome.Skipped;
            }
            if (gpu.ExternalPin)
            {
                reason = "irqcheck.reason.externalpin";
                return GpuIrqOutcome.Skipped;
            }
            return GpuIrqOutcome.Scheduled;
        }

        internal static bool Verify(GpuIrqSample gpu, GpuIrqState state, bool displayReset, out string reason)
        {
            if (displayReset)
            {
                reason = "irqcheck.reason.reset";
                return false;
            }
            if (gpu.SeenBeyondMask || (gpu.Seen & ~state.Target) != 0)
            {
                reason = "irqcheck.reason.ignored";
                return false;
            }
            double lowerBound = Math.Max(state.BaselineP99 * 2.0, state.BaselineP99 + 100.0);
            if (state.BaselineP99 > 0.0 && gpu.P99Us > lowerBound)
            {
                reason = "irqcheck.reason.slower";
                return false;
            }
            reason = "";
            return true;
        }

        private static string ServiceOf(string driver)
        {
            string driverOffset = driver ?? "";
            int matchIndex = driverOffset.LastIndexOf('.');
            if (matchIndex <= 0)
            {
                return driverOffset;
            }
            return driverOffset.Substring(0, matchIndex);
        }

        internal static GpuIrqSample PickGpu(List<IrqDevice> devices, List<DriverInterrupt> drivers, string ownedDevice)
        {
            GpuIrqSample gpuIrqSample = null;
            if (devices == null || drivers == null)
            {
                return null;
            }
            foreach (IrqDevice device in devices)
            {
                if (device == null || !string.Equals(device.ClassGuid, "{4d36e968-e325-11ce-bfc1-08002be10318}", StringComparison.OrdinalIgnoreCase) || !string.Equals(device.Bus, "PCI", StringComparison.OrdinalIgnoreCase) || device.Service.Length == 0)
                {
                    continue;
                }
                if (devices.Exists(other => other != null && other != device &&
                    string.Equals(other.Service, device.Service, StringComparison.OrdinalIgnoreCase))) continue;
                DriverInterrupt driverInterrupt = null;
                foreach (DriverInterrupt driver in drivers)
                {
                    if (driver != null && string.Equals(ServiceOf(driver.Driver), device.Service, StringComparison.OrdinalIgnoreCase))
                    {
                        driverInterrupt = driver;
                        break;
                    }
                }
                if (driverInterrupt != null)
                {
                    GpuIrqSample gpuIrqSample2 = new GpuIrqSample();
                    gpuIrqSample2.DeviceId = device.InstanceId;
                    gpuIrqSample2.Name = device.Name;
                    gpuIrqSample2.Driver = driverInterrupt.Driver ?? "";
                    gpuIrqSample2.DriverVersion = device.DriverVersion ?? "";
                    gpuIrqSample2.ObservedProcessors = driverInterrupt.Processors;
                    gpuIrqSample2.Events = driverInterrupt.Dpc;
                    gpuIrqSample2.P99Us = IrqPercentile.ApproxUs(driverInterrupt.DpcBuckets, driverInterrupt.DpcMaxUs, 0.99);
                    gpuIrqSample2.MaxUs = driverInterrupt.DpcMaxUs;
                    gpuIrqSample2.MultiMessage = device.MessageLimit > 1;
                    gpuIrqSample2.ConfigurationKnown = device.ConfigurationKnown;
                    gpuIrqSample2.ExternalPin = device.IsPinned && !string.Equals(device.InstanceId, ownedDevice ?? "", StringComparison.OrdinalIgnoreCase);
                    GpuIrqSample gpuIrqSample3 = gpuIrqSample2;
                    if (gpuIrqSample == null || gpuIrqSample3.Events > gpuIrqSample.Events)
                    {
                        gpuIrqSample = gpuIrqSample3;
                    }
                }
            }
            return gpuIrqSample;
        }

        internal static List<SlowDriver> SlowDrivers(List<DriverInterrupt> drivers, List<IrqDevice> devices)
        {
            List<SlowDriver> list = new List<SlowDriver>();
            if (drivers == null)
            {
                return list;
            }
            foreach (DriverInterrupt driver in drivers)
            {
                if (driver == null || string.IsNullOrEmpty(driver.Driver) || DriverDeviceResolver.IsFramework(driver.Driver))
                {
                    continue;
                }
                double approxUsResult = IrqPercentile.ApproxUs(driver.DpcBuckets, driver.DpcMaxUs, 0.99);
                if (driver.DpcOver1Ms <= 0 && (driver.Dpc < 100 || approxUsResult < 500.0))
                {
                    continue;
                }
                string device = "";
                if (devices != null)
                {
                    foreach (IrqDevice device2 in devices)
                    {
                        if (device2 != null && string.Equals(device2.Service, ServiceOf(driver.Driver), StringComparison.OrdinalIgnoreCase))
                        {
                            if (device.Length != 0) { device = ""; break; }
                            device = device2.Name ?? "";
                        }
                    }
                }
                list.Add(new SlowDriver
                {
                    Driver = driver.Driver,
                    Device = device,
                    MaxUs = driver.DpcMaxUs,
                    P99Us = approxUsResult,
                    Over1Ms = driver.DpcOver1Ms,
                    Events = driver.Dpc
                });
            }
            list.Sort((SlowDriver a, SlowDriver b) => b.MaxUs.CompareTo(a.MaxUs));
            if (list.Count > 5)
            {
                list.RemoveRange(5, list.Count - 5);
            }
            return list;
        }

        internal static string EncodeSlow(List<SlowDriver> slow, long ticks)
        {
            List<string> list = new List<string>();
            list.Add("1");
            list.Add(ticks.ToString(CultureInfo.InvariantCulture));
            List<string> list2 = list;
            foreach (SlowDriver item in slow)
            {
                list2.Add(Uri.EscapeDataString(item.Driver) + "," + Uri.EscapeDataString(item.Device) + "," + item.MaxUs.ToString("F0", CultureInfo.InvariantCulture) + "," + item.P99Us.ToString("F0", CultureInfo.InvariantCulture) + "," + item.Over1Ms.ToString(CultureInfo.InvariantCulture) + "," + item.Events.ToString(CultureInfo.InvariantCulture));
            }
            return string.Join("|", list2.ToArray());
        }

        private static string FuseToken(string deviceId, string version)
        {
            return (deviceId ?? "").ToUpperInvariant() + "#" + (version ?? "");
        }

        internal static bool IsFused(string deviceId, string version)
        {
            string b = FuseToken(deviceId, version);
            string[] loadStrParts = Settings.LoadStr("GpuIrqFuseV1", "").Split('\n');
            foreach (string entryText in loadStrParts)
            {
                if (string.Equals(entryText.Trim(), b, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private static void AddFuse(string deviceId, string version)
        {
            if (!IsFused(deviceId, version))
            {
                string gpuIrqFuseV1Value = Settings.LoadStr("GpuIrqFuseV1", "");
                Settings.SaveStr("GpuIrqFuseV1", (gpuIrqFuseV1Value.Length == 0) ? FuseToken(deviceId, version) : (gpuIrqFuseV1Value + "\n" + FuseToken(deviceId, version)));
            }
        }

        private static bool SameDevice(GpuIrqSample gpu, GpuIrqState state)
        {
            if (gpu != null)
            {
                return string.Equals(gpu.DeviceId, state.DeviceId, StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }

        public static GpuIrqResult Inspect(int windowMs, Func<bool> cancelled, Action<float> progress = null)
        {
            lock (lk)
            {
                GpuIrqResult gpuIrqResult = new GpuIrqResult();
                if (cancelled != null && cancelled())
                {
                    gpuIrqResult.Outcome = GpuIrqOutcome.Cancelled;
                    return gpuIrqResult;
                }
                if (!Elevated())
                {
                    gpuIrqResult.Detail = Lang.T("irqcheck.needadmin");
                    return gpuIrqResult;
                }
                // 多处理器组仍可采样诊断 亲和策略仅支持写入单组掩码
                bool supportsPlacement = !CpuTopology.MultiGroup;
                GpuIrqState gpuIrqState = LoadState();
                if (supportsPlacement && gpuIrqState.Phase == GpuIrqPhase.Pending)
                {
                    gpuIrqResult.Outcome = (AwaitingReboot(gpuIrqState) ? GpuIrqOutcome.AwaitingReboot : GpuIrqOutcome.NeedsVerification);
                    return gpuIrqResult;
                }
                string error;
                InterruptAttributionResult interruptAttributionResult = Capture(cancelled, progress, out error, Math.Max(1000, Math.Min(120000, windowMs)));
                if (cancelled != null && cancelled())
                {
                    gpuIrqResult.Outcome = GpuIrqOutcome.Cancelled;
                    return gpuIrqResult;
                }
                if (interruptAttributionResult == null || !interruptAttributionResult.Ok || interruptAttributionResult.Lossy || interruptAttributionResult.Incomplete)
                {
                    gpuIrqResult.Outcome = ((cancelled != null && cancelled()) ? GpuIrqOutcome.Cancelled : GpuIrqOutcome.Failed);
                    gpuIrqResult.Detail = ((interruptAttributionResult == null) ? error : Lang.T("irqcheck.lossy"));
                    return gpuIrqResult;
                }
                List<IrqDevice> devices = Devices();
                gpuIrqResult.Slow = SlowDrivers(interruptAttributionResult.Drivers, devices);
                gpuIrqResult.Gpu = PickGpu(devices, interruptAttributionResult.Drivers, (gpuIrqState.Phase == GpuIrqPhase.Applied) ? gpuIrqState.DeviceId : null);
                if (!supportsPlacement)
                {
                    gpuIrqResult.Outcome = GpuIrqOutcome.Skipped;
                    gpuIrqResult.Detail = Lang.T("irq.exact.unsupported");
                    return gpuIrqResult;
                }
                ulong allMask = CpuTopology.AllMask;
                gpuIrqResult.Region = GameRegion(Plan(), allMask, CpuTopology.PhysicalCoreMasks());
                gpuIrqResult.Target = TargetFor(gpuIrqResult.Region, allMask, CpuTopology.PerfMask, CpuTopology.Hybrid);
                string reason;
                gpuIrqResult.Outcome = Evaluate(gpuIrqResult.Gpu, gpuIrqResult.Region, gpuIrqResult.Target, out reason);
                if (gpuIrqResult.Outcome == GpuIrqOutcome.Scheduled)
                {
                    if (IsFused(gpuIrqResult.Gpu.DeviceId, gpuIrqResult.Gpu.DriverVersion))
                    {
                        gpuIrqResult.Outcome = GpuIrqOutcome.Skipped;
                        reason = "irqcheck.reason.fused";
                    }
                    else
                    {
                        gpuIrqResult.Outcome = GpuIrqOutcome.NeedsPlacement;
                    }
                }
                gpuIrqResult.Detail = (string.IsNullOrEmpty(reason) ? "" : Lang.T(reason));
                return gpuIrqResult;
            }
        }

        internal static GpuIrqResult AfterFix(GpuIrqResult previous, GpuIrqResult fix)
        {
            if (fix == null || fix.Outcome == GpuIrqOutcome.Cancelled || fix.Outcome == GpuIrqOutcome.Failed)
            {
                return previous;
            }
            GpuIrqState gpuIrqState = LoadState();
            if (gpuIrqState.Phase == GpuIrqPhase.Pending)
            {
                GpuIrqResult gpuIrqResult = new GpuIrqResult();
                gpuIrqResult.Outcome = (AwaitingReboot(gpuIrqState) ? GpuIrqOutcome.AwaitingReboot : GpuIrqOutcome.NeedsVerification);
                return gpuIrqResult;
            }
            GpuIrqResult gpuIrqResult2 = new GpuIrqResult();
            gpuIrqResult2.Outcome = fix.Outcome;
            gpuIrqResult2.Detail = fix.Detail ?? "";
            gpuIrqResult2.Gpu = fix.Gpu;
            gpuIrqResult2.Region = fix.Region;
            gpuIrqResult2.Target = fix.Target;
            gpuIrqResult2.Slow = fix.Slow ?? new List<SlowDriver>();
            GpuIrqResult gpuIrqResult3 = gpuIrqResult2;
            switch (fix.Outcome)
            {
            case GpuIrqOutcome.Verified:
                gpuIrqResult3.Outcome = GpuIrqOutcome.Clear;
                gpuIrqResult3.Detail = "";
                break;
            case GpuIrqOutcome.Restored:
                gpuIrqResult3.Outcome = GpuIrqOutcome.NoRegion;
                gpuIrqResult3.Detail = "";
                break;
            case GpuIrqOutcome.RolledBack:
                gpuIrqResult3.Outcome = GpuIrqOutcome.Skipped;
                gpuIrqResult3.Detail = Lang.T("irqcheck.reason.fused");
                break;
            }
            return gpuIrqResult3;
        }

        public static GpuIrqResult Run(Func<bool> cancelled, Action<float> progress)
        {
            lock (lk)
            {
                GpuIrqResult gpuIrqResult = new GpuIrqResult();
                if (cancelled != null && cancelled())
                {
                    gpuIrqResult.Outcome = GpuIrqOutcome.Cancelled;
                    return gpuIrqResult;
                }
                if (!Elevated())
                {
                    gpuIrqResult.Outcome = GpuIrqOutcome.Failed;
                    gpuIrqResult.Detail = Lang.T("irqcheck.needadmin");
                    return gpuIrqResult;
                }
                if (CpuTopology.MultiGroup)
                {
                    gpuIrqResult.Outcome = GpuIrqOutcome.Failed;
                    gpuIrqResult.Detail = Lang.T("irq.exact.unsupported");
                    return gpuIrqResult;
                }
                GpuIrqState gpuIrqState = LoadState();
                if (AwaitingReboot(gpuIrqState))
                {
                    // 旧版留下的待重启调整 重启显卡驱动让它生效 无法立即重启就恢复原值 不等重启电脑
                    string restartDetail;
                    if (RestartGpu(gpuIrqState.DeviceId, out restartDetail) == IrqRestartResult.Restarted)
                        engine.MarkRestarted(gpuIrqState.DeviceId);
                    else
                    {
                        bool reverted = Restore(gpuIrqState.DeviceId);
                        AddFuse(gpuIrqState.DeviceId, gpuIrqState.DriverVersion);
                        gpuIrqState.Phase = GpuIrqPhase.Skipped;
                        gpuIrqState.Reason = "irqcheck.reason.norestart";
                        Save(gpuIrqState);
                        gpuIrqResult.Outcome = GpuIrqOutcome.Skipped;
                        gpuIrqResult.Detail = Lang.T("irqcheck.reason.norestart") + (reverted ? "" : " · " + Lang.T("irqcheck.restorefailed"));
                        return gpuIrqResult;
                    }
                }
                string error;
                InterruptAttributionResult interruptAttributionResult = Capture(cancelled, progress, out error);
                if (cancelled != null && cancelled())
                {
                    gpuIrqResult.Outcome = GpuIrqOutcome.Cancelled;
                    return gpuIrqResult;
                }
                if (interruptAttributionResult == null)
                {
                    bool wasCancelled = cancelled != null && cancelled();
                    gpuIrqResult.Outcome = (wasCancelled ? GpuIrqOutcome.Cancelled : GpuIrqOutcome.Failed);
                    gpuIrqResult.Detail = error;
                    return gpuIrqResult;
                }
                if (!interruptAttributionResult.Ok || interruptAttributionResult.Lossy || interruptAttributionResult.Incomplete)
                {
                    gpuIrqResult.Outcome = GpuIrqOutcome.Failed;
                    gpuIrqResult.Detail = ((interruptAttributionResult.Lossy || interruptAttributionResult.Incomplete) ? Lang.T("irqcheck.lossy") : interruptAttributionResult.Error);
                    return gpuIrqResult;
                }
                List<IrqDevice> devices = Devices();
                long ticks = DateTime.UtcNow.Ticks;
                gpuIrqResult.Slow = SlowDrivers(interruptAttributionResult.Drivers, devices);
                Settings.SaveStr("GpuIrqSlowV1", EncodeSlow(gpuIrqResult.Slow, ticks));
                bool recoveryRequired = gpuIrqState.Phase == GpuIrqPhase.Pending || gpuIrqState.Phase == GpuIrqPhase.Applied;
                GpuIrqSample gpuIrqSample = (gpuIrqResult.Gpu = PickGpu(devices, interruptAttributionResult.Drivers, recoveryRequired ? gpuIrqState.DeviceId : null));
                ulong allMask = CpuTopology.AllMask;
                gpuIrqResult.Region = GameRegion(Plan(), allMask, CpuTopology.PhysicalCoreMasks());
                gpuIrqResult.Target = TargetFor(gpuIrqResult.Region, allMask, CpuTopology.PerfMask, CpuTopology.Hybrid);
                gpuIrqState.CheckedTicks = ticks;
                if (gpuIrqState.Phase == GpuIrqPhase.Pending)
                {
                    if (!SameDevice(gpuIrqSample, gpuIrqState) || gpuIrqSample.Events < MinEvents || !gpuIrqSample.HasProcessorEvidence)
                    {
                        Save(gpuIrqState);
                        gpuIrqResult.Outcome = GpuIrqOutcome.NoEvidence;
                        return gpuIrqResult;
                    }
                    gpuIrqState.Seen = gpuIrqSample.Seen;
                    string reason;
                    // The historical DPC check alone cannot prove interrupt placement.
                    bool? placement = ConfirmIsr(gpuIrqState, cancelled);
                    if (!placement.HasValue || (cancelled != null && cancelled()))
                    {
                        gpuIrqResult.Outcome = cancelled != null && cancelled() ? GpuIrqOutcome.Cancelled : GpuIrqOutcome.Failed;
                        gpuIrqResult.Detail = Lang.Text("生效后 ISR 证据不足，保留原备份。", "Insufficient ISR evidence after the change took effect. Backup retained.");
                        return gpuIrqResult;
                    }
                    if (!placement.Value) reason = "irqcheck.reason.ignored";
                    else reason = "";
                    if (placement.Value && Verify(gpuIrqSample, gpuIrqState, DisplayResetSince(engine.RestartedUtc(gpuIrqState.DeviceId)), out reason))
                    {
                        gpuIrqState.Phase = GpuIrqPhase.Applied;
                        gpuIrqState.Reason = "";
                        gpuIrqResult.Outcome = GpuIrqOutcome.Verified;
                        Logger.Success(() => string.Format(Lang.T("log.irqcheck.verified"), gpuIrqState.DeviceName, GpuIrqCheck.MaskText(gpuIrqState.Target)));
                    }
                    else
                    {
                        bool restoreSucceeded = RestoreAndRestart(gpuIrqState.DeviceId);
                        AddFuse(gpuIrqState.DeviceId, gpuIrqState.DriverVersion);
                        gpuIrqState.Phase = GpuIrqPhase.RolledBack;
                        gpuIrqState.Reason = reason;
                        gpuIrqResult.Outcome = GpuIrqOutcome.RolledBack;
                        gpuIrqResult.Detail = Lang.T(reason) + (restoreSucceeded ? "" : (" · " + Lang.T("irqcheck.restorefailed")));
                        Logger.Error(string.Format(Lang.T("log.irqcheck.rolledback"), gpuIrqState.DeviceName, Lang.T(reason)));
                    }
                    Save(gpuIrqState);
                    return gpuIrqResult;
                }
                string reason2;
                GpuIrqOutcome gpuIrqOutcome = Evaluate(gpuIrqSample, gpuIrqResult.Region, gpuIrqResult.Target, out reason2);
                if (gpuIrqSample != null)
                {
                    gpuIrqState.Seen = gpuIrqSample.Seen;
                    if (!recoveryRequired)
                    {
                        gpuIrqState.DeviceId = gpuIrqSample.DeviceId;
                        gpuIrqState.DriverVersion = gpuIrqSample.DriverVersion;
                    }
                    gpuIrqState.DeviceName = gpuIrqSample.Name;
                }
                gpuIrqState.Region = gpuIrqResult.Region;
                switch (gpuIrqOutcome)
                {
                case GpuIrqOutcome.Scheduled:
                {
                    if (IsFused(gpuIrqSample.DeviceId, gpuIrqSample.DriverVersion))
                    {
                        gpuIrqOutcome = GpuIrqOutcome.Skipped;
                        gpuIrqState.Phase = GpuIrqPhase.Skipped;
                        gpuIrqState.Reason = "irqcheck.reason.fused";
                        break;
                    }
                    string failure;
                    if (!Write(gpuIrqSample.DeviceId, gpuIrqResult.Target, out failure))
                    {
                        gpuIrqOutcome = GpuIrqOutcome.Failed;
                        gpuIrqResult.Detail = failure;
                        break;
                    }
                    // 重启显卡驱动让新分配立即生效 无法立即重启就恢复原值 这版驱动不再尝试
                    string restartDetail;
                    if (RestartGpu(gpuIrqSample.DeviceId, out restartDetail) != IrqRestartResult.Restarted)
                    {
                        bool reverted = Restore(gpuIrqSample.DeviceId);
                        AddFuse(gpuIrqSample.DeviceId, gpuIrqSample.DriverVersion);
                        gpuIrqOutcome = GpuIrqOutcome.Skipped;
                        gpuIrqState.Phase = GpuIrqPhase.Skipped;
                        gpuIrqState.Reason = "irqcheck.reason.norestart";
                        gpuIrqResult.Detail = Lang.T("irqcheck.reason.norestart") + (reverted ? "" : " · " + Lang.T("irqcheck.restorefailed"));
                        Logger.Warn(Logger.Format("显卡中断 {0} | 显卡驱动无法立即重启，已恢复原值 {1}", "GPU IRQ {0} | The display driver could not restart now; original values restored {1}",
                            gpuIrqSample.Name, restartDetail));
                        break;
                    }
                    engine.MarkRestarted(gpuIrqSample.DeviceId);
                    gpuIrqState.Phase = GpuIrqPhase.Pending;
                    gpuIrqState.DeviceId = gpuIrqSample.DeviceId;
                    gpuIrqState.DriverVersion = gpuIrqSample.DriverVersion;
                    gpuIrqState.Target = gpuIrqResult.Target;
                    gpuIrqState.BaselineP99 = gpuIrqSample.P99Us;
                    gpuIrqState.Reason = "";
                    Logger.Warn(() => string.Format(Lang.T("log.irqcheck.scheduled"), gpuIrqSample.Name, gpuIrqSample.ObservedProcessorText(), GpuIrqCheck.MaskText(gpuIrqResult.Target)));
                    break;
                }
                case GpuIrqOutcome.NoRegion:
                    if (recoveryRequired)
                    {
                        bool restoreSucceeded2 = RestoreAndRestart(gpuIrqState.DeviceId);
                        gpuIrqOutcome = GpuIrqOutcome.Restored;
                        if (!restoreSucceeded2)
                        {
                            gpuIrqResult.Detail = Lang.T("irqcheck.restorefailed");
                        }
                    }
                    gpuIrqState.Phase = GpuIrqPhase.NoRegion;
                    gpuIrqState.Reason = "";
                    break;
                case GpuIrqOutcome.Clear:
                    gpuIrqState.Phase = ((recoveryRequired && gpuIrqState.Phase == GpuIrqPhase.Applied) ? GpuIrqPhase.Applied : GpuIrqPhase.Clear);
                    gpuIrqState.Reason = "";
                    break;
                case GpuIrqOutcome.Skipped:
                    gpuIrqState.Phase = GpuIrqPhase.Skipped;
                    gpuIrqState.Reason = reason2;
                    break;
                case GpuIrqOutcome.NoTarget:
                    gpuIrqState.Phase = GpuIrqPhase.Skipped;
                    gpuIrqState.Reason = "irqcheck.reason.notarget";
                    break;
                }
                gpuIrqResult.Outcome = gpuIrqOutcome;
                if (gpuIrqOutcome != 0)
                {
                    Save(gpuIrqState);
                }
                return gpuIrqResult;
            }
        }

        public static bool RestoreAll()
        {
            lock (lk)
            {
                GpuIrqState state = LoadState();
                bool pinned = state.Phase == GpuIrqPhase.Pending || state.Phase == GpuIrqPhase.Applied;
                bool hooksRestoreAllSucceeded = HooksRestoreAll();
                if (hooksRestoreAllSucceeded)
                {
                    Settings.SaveStr("GpuIrqCheckV1", "");
                    // 原分配立即生效 显卡驱动无法立即重启时在它下次启动时生效
                    string detail;
                    if (pinned && !string.IsNullOrEmpty(state.DeviceId)) RestartGpu(state.DeviceId, out detail);
                }
                return hooksRestoreAllSucceeded;
            }
        }

        private static void Save(GpuIrqState state)
        {
            Settings.SaveStr("GpuIrqCheckV1", state.Encode());
        }

        private static InterruptAttributionResult Capture(Func<bool> cancelled, Action<float> progress, out string error, int windowMs = 120000)
        {
            error = "";
#if PAVISE_SELFTEST
            if (CaptureForTest == null) throw new InvalidOperationException("Unmocked interrupt attribution capture");
            return CaptureForTest(cancelled, progress, out error, windowMs);
#else
            InterruptAttribution interruptAttribution = new InterruptAttribution();
            try
            {
                if (!interruptAttribution.Start(cancelled))
                {
                    if (cancelled == null || !cancelled())
                        error = InterruptAttribution.StartFailureText(interruptAttribution);
                    return null;
                }
                Stopwatch stopwatch = Stopwatch.StartNew();
                while (true)
                {
                    long elapsedMilliseconds = stopwatch.ElapsedMilliseconds;
                    if (progress != null)
                    {
                        progress(Math.Min(1f, (float)elapsedMilliseconds / (float)windowMs));
                    }
                    if (cancelled != null && cancelled())
                    {
                        interruptAttribution.Stop();
                        return null;
                    }
                    if (elapsedMilliseconds >= windowMs)
                    {
                        break;
                    }
                    Thread.Sleep(200);
                }
                InterruptAttributionResult interruptAttributionResult = interruptAttribution.Stop();
                if (!string.IsNullOrEmpty(interruptAttributionResult.Error))
                {
                    error = interruptAttributionResult.Error;
                    return null;
                }
                return interruptAttributionResult;
            }
            catch (Exception ex)
            {
                error = ex.GetType().Name;
                try
                {
                    interruptAttribution.Stop();
                }
                catch
                {
                }
                return null;
            }
#endif
        }

        internal static bool DisplayResetSinceBoot()
        {
            return DisplayResetSince(null);
        }

        // 调整生效以来出现过显卡驱动超时重置 Pavise 自己重启驱动之后再留 15 秒余量
        internal static bool DisplayResetSince(DateTime? restartedUtc)
        {
            try
            {
                DateTime since = DateTime.UtcNow - TimeSpan.FromMilliseconds(Native.GetTickCount64());
                if (restartedUtc.HasValue && restartedUtc.Value + TimeSpan.FromSeconds(15) > since) since = restartedUtc.Value + TimeSpan.FromSeconds(15);
                string query = "*[System[Provider[@Name='Display'] and (EventID=4101) and TimeCreated[@SystemTime>='" + since.ToString("yyyy-MM-ddTHH:mm:ss.000Z", CultureInfo.InvariantCulture) + "']]]";
                using (EventLogReader eventLogReader = new EventLogReader(new EventLogQuery("System", PathType.LogName, query)))
                {
                    using (EventRecord eventRecord = eventLogReader.ReadEvent())
                    {
                        return eventRecord != null;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool Elevated()
        {
            return Native.IsElevated();
        }

        private static List<IrqDevice> Devices()
        {
            try
            {
                return IrqDeviceInventory.Enumerate();
            }
            catch
            {
                return new List<IrqDevice>();
            }
        }

        private static AutoCorePlan Plan()
        {
            AutoCoreStatus status = AutoCores.Status;
            if (!status.Manual || !status.Engaged || status.Pending)
            {
                return null;
            }
            return status.Plan;
        }

#if PAVISE_SELFTEST
        internal static Func<string, IrqRebootState> RebootStateForTest;
        internal delegate InterruptAttributionResult CaptureHook(Func<bool> cancelled, Action<float> progress, out string error, int windowMs);
        internal delegate bool WriteHook(string deviceId, ulong mask, out string failure);
        // 自检构建不开内核中断采样 也不改显卡中断亲和策略 都交给替身 没注入就当场拒绝
        internal static CaptureHook CaptureForTest = null;
        internal static WriteHook WriteForTest = null;
        internal static Func<string, bool> RestoreForTest = null;
#endif

        private static bool? ConfirmIsr(GpuIrqState state, Func<bool> cancelled)
        {
#if PAVISE_SELFTEST
            // Legacy self-tests must never open a kernel logger.
            return null;
#else
            try
            {
                if (RebootState(state.DeviceId) != IrqRebootState.Rebooted) return null;
                Func<bool> stop = () => cancelled != null && cancelled();
                string boot = BootSessionIdentity.Read();
                var before = IrqInventory.Read();
                var grid = new IrqTraceGrid(IrqProcessorTimes.Count());
                InterruptAttributionResult trace;
                // 只读的 3 秒内核采样 只用来核对这块显卡的 ISR 落点
                using (var probe = new InterruptAttribution(grid))
                {
                    if (!probe.Start(stop)) return null;
                    long from = Stopwatch.GetTimestamp(), deadline = from + 3 * Stopwatch.Frequency;
                    grid.Begin(from);
                    while (Stopwatch.GetTimestamp() < deadline && !grid.Overflow)
                    {
                        if (stop()) return null;
                        Thread.Sleep(100);
                    }
                    grid.End(Stopwatch.GetTimestamp());
                    trace = probe.Stop();
                }
                if (stop() || trace == null || !trace.Ok || !string.IsNullOrEmpty(trace.Error) || boot != BootSessionIdentity.Read()) return null;
                var after = IrqInventory.Read();
                var endpoint = after.Find(state.DeviceId);
                if (endpoint == null || endpoint.Device.DriverVersion != state.DriverVersion ||
                    !IrqPolicyValues.Pin(state.Target).Same(IrqPolicy.Store.Read(state.DeviceId))) return null;
                return IsrPlacement(grid, before, after, state.DeviceId, state.Target);
            }
            catch (Exception) { return null; }
#endif
        }

        internal const int MinimumIsr = 100;

        // 只认采样前后都归这台设备独占的中断向量 设备或资源表有变化就不下结论
        // null 表示证据不足 和实测落在目标之外区分开
        internal static bool? IsrPlacement(IrqTraceGrid grid, IrqInventory before, IrqInventory after, string deviceId, ulong target)
        {
            if (grid == null || before == null || after == null || target == 0) return null;
            IrqEndpoint endpoint = after.Find(deviceId), previous = before.Find(deviceId);
            if (endpoint == null || !endpoint.Same(previous) || !before.Map.Known || !after.Map.Known
                || !endpoint.Exclusive || endpoint.Lines != 1 || endpoint.Assigned == 0) return null;
            ulong seen = 0;
            long isr = 0;
            foreach (var pair in grid.Vectors)
            {
                if (string.IsNullOrEmpty(pair.Value.Handler) || before.Map.Owner(pair.Key) != endpoint.Pdo
                    || after.Map.Owner(pair.Key) != endpoint.Pdo) continue;
                seen |= 1UL << (pair.Key >> 16);
                isr += pair.Value.Counts.Isr;
            }
            if (seen == 0 || isr < MinimumIsr) return null;
            return ((seen | endpoint.Assigned) & ~target) == 0;
        }

        private static IrqRebootState RebootState(string deviceId)
        {
#if PAVISE_SELFTEST
            if (RebootStateForTest != null) return RebootStateForTest(deviceId);
#endif
            return engine.GetRebootState(deviceId);
        }

        private static bool Write(string deviceId, ulong mask, out string failure)
        {
            failure = "";
#if PAVISE_SELFTEST
            if (WriteForTest == null) throw new InvalidOperationException("Unmocked GPU interrupt affinity write");
            return WriteForTest(deviceId, mask, out failure);
#else
            bool blocked = false;
            bool enableSucceeded = IrqPolicy.Exclusive(delegate
            {
                blocked = IrqPolicy.Store.Backup(deviceId) != null || !IrqPolicy.CanAssign(IrqInventory.Read().Find(deviceId));
                return !blocked && engine.Enable(new List<string> { deviceId }, mask);
            });
            if (!enableSucceeded)
            {
                failure = blocked ? Lang.Text("存在中断备份或无法确认独占资源", "IRQ backup exists or exclusive resources unconfirmed") :
                    engine.LastResult.Describe();
            }
            return enableSucceeded;
#endif
        }

        private static bool Restore(string deviceId)
        {
#if PAVISE_SELFTEST
            if (RestoreForTest == null) throw new InvalidOperationException("Unmocked GPU interrupt affinity restore");
            return RestoreForTest(deviceId);
#else
            return engine.RestoreOnly(new List<string> { deviceId });
#endif
        }

        private static IrqRestartResult RestartGpu(string deviceId, out string detail)
        {
            try { return IrqDeviceRestart.Restart(deviceId, out detail); }
            catch (Exception e) { detail = e.Message; return IrqRestartResult.Failed; }
        }

        // 恢复原值后重启显卡驱动 原分配立即生效 无法立即重启时在它下次启动时生效
        private static bool RestoreAndRestart(string deviceId)
        {
            if (!Restore(deviceId)) return false;
            string detail;
            RestartGpu(deviceId, out detail);
            return true;
        }

        private static bool HooksRestoreAll()
        {
#if PAVISE_SELFTEST
            if (RestoreForTest == null) throw new InvalidOperationException("Unmocked GPU interrupt affinity restore all");
            return RestoreForTest(null);
#else
            return engine.Disable(null);
#endif
        }
    }
}
