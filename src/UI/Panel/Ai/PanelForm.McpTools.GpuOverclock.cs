using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private static readonly string[] McpOcItems = { "core", "mem", "power_percent", "temp_limit", "locked_core", "voltage", "curve" };

        private IEnumerable<McpTool> McpGpuOverclockTools()
        {
            yield return new McpTool("get_gpu_overclock",
                "Read GPU overclocking: driver ranges (NVIDIA core/mem are offsets in MHz, AMD core/mem are absolute max clocks in MHz; power is percent of default), "
                + "the applied profile, pending changes on the Overclock page, five named slots, apply-at-startup, recovery status and live telemetry.",
                new McpSchema(), true, args => McpGpuOverclockState());

            yield return new McpTool("gpu_overclock_draft",
                "Apply or discard the pending changes on the Overclock page. Applying uses the same operation as Apply Changes. Read the draft and present it for user approval before applying.",
                new McpSchema().Str("action", "Apply Changes or Undo Changes.", true, new[] { "apply", "discard" })
                    .Str("draft_token", "Token from the current pending changes. Required for applying.", false)
                    .Bool("confirmed", "True only after the user approves applying this draft.", false), false, McpGpuOverclockDraft);

            yield return new McpTool("set_gpu_overclock",
                "Change and immediately apply GPU overclocking (clocks, memory, power, temperature, fan, core voltage, voltage-frequency curve / undervolt). Omitted fields keep only active settings still controlled by Pavise. List fields in 'defaults' to restore their original values. "
                + "Values are clamped to the driver range. Pavise restores defaults when it exits, on a GPU driver reset (and pauses), and after a crash (and pauses). An unstable overclock can crash games or the driver.",
                new McpSchema().Int("core", "NVIDIA: core clock offset MHz. AMD: max core clock MHz.", false)
                    .Int("mem", "NVIDIA: memory clock offset MHz. AMD: max memory clock MHz.", false)
                    .Int("power_percent", "Power limit, percent of the default (100 = default).", false)
                    .Int("temp_limit", "Temperature limit in C (NVIDIA only).", false)
                    .Int("locked_core", "Lock the core clock to this MHz.", false)
                    .Int("voltage", "NVIDIA: extra core voltage percent 0-100 (like Afterburner's Core Voltage %). AMD: core voltage in mV.", false)
                    .Int("undervolt_mv", "NVIDIA voltage-frequency curve: lock undervolt_mhz at this voltage point (mV); points above are flattened. Replaces the core offset.", false)
                    .Int("undervolt_mhz", "Target core clock MHz for undervolt_mv.", false)
                    .Int("undervolt_lower_offset", "Offset MHz for curve points below undervolt_mv (default 0), capped at undervolt_mhz.", false)
                    .Str("curve", "NVIDIA voltage-frequency curve offsets 'mV:offsetMHz' separated by commas; each offset applies from that voltage up to the next listed one. Replaces the core offset.", false)
                    .Str("defaults", "Comma list of items to return to default: core, mem, power_percent, temp_limit, locked_core, voltage, curve.", false)
                    .Str("fan_mode", "auto, fixed or curve.", false, new[] { "auto", "fixed", "curve" })
                    .Int("fan_percent", "Fixed fan speed percent. Selects fixed mode if fan_mode is omitted.", false, 0, 100)
                    .Str("fan_curve", "Fan curve points 'tempC:percent' separated by commas. Selects curve mode if fan_mode is omitted.", false), false,
                McpSetGpuOverclock);

            yield return new McpTool("reset_gpu_overclock",
                "Restore every GPU setting Pavise changed to its original value and clear the edited profile, like Afterburner's Reset.",
                new McpSchema(), false,
                args =>
                {
                    string reason;
                    if (!GpuOverclock.Reset(out reason)) throw new McpToolException(reason);
                    return McpGpuOverclockState();
                });

            yield return new McpTool("set_gpu_overclock_options",
                "Configure startup or clear a pause without applying overclocking.",
                new McpSchema().Bool("apply_at_startup", "Apply the saved overclock when Pavise starts.", false)
                    .Bool("clear_pause", "true to clear the pause.", false), false,
                args =>
                {
                    if (args.Has("prefer_pavise")) throw new McpToolException("Unsupported option. Omit prefer_pavise.");
                    if (!args.Has("apply_at_startup") && !args.Has("clear_pause")) throw new McpToolException("Pass apply_at_startup or clear_pause");
                    if (args.Has("clear_pause") && args.Bool("clear_pause") && !GpuOverclock.ClearSuspend())
                        throw new McpToolException("Could not clear the pause. Complete GPU recovery first.");
                    if (args.Has("apply_at_startup"))
                    {
                        bool startup = args.Bool("apply_at_startup");
                        GpuOverclock.ApplyAtStartup = startup;
                        if (GpuOverclock.ApplyAtStartup != startup) throw new McpToolException("Could not save Apply at startup");
                    }
                    SyncMcpGpuProfiles();
                    return McpGpuOverclockState();
                });

            yield return new McpTool("gpu_overclock_profile",
                "Create, save, rename, load or delete a GPU profile. Saving and deleting do not write to the GPU. Loading immediately applies the saved settings.",
                new McpSchema().Str("action", "Choose a profile operation. clear is an alias for delete.", true, new[] { "create", "save", "rename", "load", "clear", "delete" })
                    .Int("slot", "Slot 1-5. For create, omit to use the first free slot.", false, 1, GpuOverclock.SlotCount)
                    .Str("name", "Profile name, 1-16 characters. Required for rename. Optional for create or save.", false)
                    .Str("source", "What to save for create or save. current is the current saved configuration. draft is the settings on the Overclock page.", false, new[] { "current", "draft" }), false,
                McpGpuOverclockProfile);
        }

        private object McpGpuOverclockDraft(McpArgs args)
        {
            if (args.Str("action") == "discard")
            {
                OnUi(() =>
                {
                    if (gpuOcBusy) throw new McpToolException("GPU changes are in progress");
                    if (!GpuOcDirty) throw new McpToolException("There are no pending GPU changes");
                    UndoGpuOcDraft();
                });
                return McpGpuOverclockState();
            }

            if (!args.Has("confirmed") || !args.Bool("confirmed"))
                throw new McpToolException("User confirmation is required to apply the GPU draft");
            string token = args.Str("draft_token");
            var completion = new TaskCompletionSource<string>();
            bool wait = InvokeRequired;
            int generation = mcpInvokingGeneration ?? Volatile.Read(ref mcpGeneration);
            OnUi(() =>
            {
                if (gpuOcBusy) throw new McpToolException("GPU changes are in progress");
                if (!GpuOcDirty) throw new McpToolException("There are no pending GPU changes");
                if (GpuOverclock.SuspendReason.Length != 0) throw new McpToolException("Overclocking is paused");
                if (token != McpGpuDraftToken())
                    throw new McpToolException("The pending GPU changes changed. Read the updated draft and confirm again.");
                ApplyGpuOc((ok, reason) => completion.TrySetResult(ok ? null :
                    string.IsNullOrWhiteSpace(reason) ? "GPU changes could not be applied" : reason));
            });
            if (!wait) return McpMap("state", "applying");
            while (!completion.Task.Wait(1000))
                if (IsDisposed || generation != Volatile.Read(ref mcpGeneration)) throw new McpToolException("MCP server is stopping");
            if (completion.Task.Result != null) throw new McpToolException(completion.Task.Result);
            return McpGpuOverclockState();
        }

        private string McpGpuDraftToken()
        {
            GpuOcProfile profile = ExpectedGpuOc(ReadGpuOcControls());
            profile.BindTo(gpuOcCaps);
            string draft = profile.Encode() + (gpuOcKeepLivePower ? "|live-power" : "");
            using (SHA256 hash = SHA256.Create())
                return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(draft)));
        }

        private Dictionary<string, object> McpGpuOverclockState()
        {
            var result = McpReadGpuOverclock();
            result["applyingDraft"] = false;
            result["draft"] = null;
            if (gpuOcBar == null) return result;
            OnUi(() =>
            {
                result["applyingDraft"] = gpuOcBusy;
                result["draft"] = GpuOcDirty
                    ? McpMap("token", McpGpuDraftToken(), "profile", McpOcProfile(ExpectedGpuOc(ReadGpuOcControls())))
                    : null;
            });
            return result;
        }

        private void SyncMcpGpuProfiles()
        {
            if (gpuOcBar == null) return;
            OnUi(() =>
            {
                if (gpuOcBar == null || gpuOcBar.IsDisposed || gpuOcBusy) return;
                gpuOcSnapshot = ReadGpuOcSnapshotQuick(gpuOcSnapshot);
                for (int i = 0; i < gpuOcNames.Length; i++) gpuOcNames[i] = SlotName(i + 1);
                RefreshGpuOcState();
            });
        }

        private object McpGpuOverclockProfile(McpArgs args)
        {
            string action = args.Str("action");
            bool creating = action == "create";
            int slot = creating && !args.Has("slot") ? GpuOverclock.FirstFreeSlot() : args.Int("slot");
            if (slot == 0) throw new McpToolException("All five GPU profiles are occupied");
            string name = args.StrOr("name", null);
            if (name != null && GpuOverclock.NormalizeSlotName(name) == null)
                throw new McpToolException("Profile name must have 1 to 16 characters");
            switch (action)
            {
                case "create":
                case "save":
                    bool occupied;
                    GpuOcProfile old = GpuOverclock.ReadSlot(slot, out occupied);
                    if (creating && occupied) throw new McpToolException("The selected slot is occupied");
                    if (occupied && old == null) throw new McpToolException("The selected profile could not be read");
                    GpuOcProfile saved = args.StrOr("source", "current") == "draft" ? OnUi(() =>
                    {
                        if (gpuOcCaps == null || gpuOcDraft == null || gpuOcBusy)
                            throw new McpToolException("The Overclock page has no editable draft");
                        return ExpectedGpuOc(ReadGpuOcControls());
                    }) : GpuOverclock.Current;
                    if (!GpuOverclock.SaveSlot(slot, saved, !occupied, name))
                        throw new McpToolException("Could not save the GPU profile");
                    break;
                case "rename":
                    if (!GpuOverclock.RenameSlot(slot, args.Str("name")))
                        throw new McpToolException("Could not rename the GPU profile");
                    break;
                case "clear":
                case "delete":
                    if (!GpuOverclock.ClearSlot(slot)) throw new McpToolException("Could not delete the GPU profile");
                    break;
                case "load":
                    GpuOcProfile profile = GpuOverclock.Slot(slot);
                    if (profile == null) throw new McpToolException("The GPU profile is empty or unreadable");
                    string reason;
                    if (!GpuOverclock.Apply(profile, out reason)) throw new McpToolException(reason);
                    Settings.SaveStr(GpuOverclock.SlotKey, slot.ToString(CultureInfo.InvariantCulture));
                    break;
                default:
                    throw new McpToolException("Unknown GPU profile operation");
            }
            SyncMcpGpuProfiles();
            var result = McpGpuOverclockState();
            result["action"] = action;
            result["slot"] = slot;
            return result;
        }

        private object McpSetGpuOverclock(McpArgs args)
        {
            string reason;
            if (!GpuOverclock.EditActive(p => EditGpuOverclock(args, p), out reason)) throw new McpToolException(reason);
            return McpGpuOverclockState();
        }

        private static void EditGpuOverclock(McpArgs args, GpuOcProfile p)
        {
            if (args.Has("core")) p.Core = args.Int("core");
            if (args.Has("mem")) p.Mem = args.Int("mem");
            if (args.Has("power_percent")) p.PowerPercent = args.Int("power_percent");
            if (args.Has("temp_limit")) p.TempLimit = args.Int("temp_limit");
            if (args.Has("locked_core")) p.LockedCore = args.Int("locked_core");
            if (args.Has("voltage")) p.Voltage = args.Int("voltage");
            if (args.Has("undervolt_mv") != args.Has("undervolt_mhz")) throw new McpToolException("Pass undervolt_mv and undervolt_mhz together");
            if (args.Has("undervolt_mv") && args.Has("curve")) throw new McpToolException("Pass either undervolt_* or curve, not both");
            if (args.Has("undervolt_mv") || args.Has("curve"))
            {
                GpuOcCaps caps = GpuOverclock.Caps;
                if (caps == null || !caps.CurveSupported) throw new McpToolException("This GPU has no voltage-frequency curve control");
                if (args.Has("undervolt_mv"))
                    p.VfCurve = GpuOcProfile.Undervolt(caps.Curve, args.Int("undervolt_mv"), args.Int("undervolt_mhz"), args.IntOr("undervolt_lower_offset", 0));
                else
                {
                    var offsets = new List<GpuVfOffset>();
                    foreach (string item in args.Str("curve").Split(','))
                    {
                        string[] pair = item.Trim().Split(':');
                        int mv, off;
                        if (pair.Length != 2 || !int.TryParse(pair[0], NumberStyles.None, CultureInfo.InvariantCulture, out mv)
                            || !int.TryParse(pair[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out off) || mv > 2000)
                            throw new McpToolException("curve must look like '800:0,900:60,1000:-100'");
                        offsets.Add(new GpuVfOffset(mv, off));
                    }
                    if (offsets.Count == 0 || offsets.Count > 255) throw new McpToolException("curve needs 1-255 points");
                    p.VfCurve = offsets;
                }
            }
            string defaults = args.StrOr("defaults", "");
            foreach (string raw in defaults.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string item = raw.Trim();
                if (Array.IndexOf(McpOcItems, item) < 0) throw new McpToolException("Unknown item in defaults: " + item);
                if (item == "core") p.Core = null;
                else if (item == "mem") p.Mem = null;
                else if (item == "power_percent") p.PowerPercent = null;
                else if (item == "temp_limit") p.TempLimit = null;
                else if (item == "voltage") p.Voltage = null;
                else if (item == "curve") p.VfCurve = null;
                else p.LockedCore = null;
            }
            if (args.Has("fan_mode"))
            {
                string mode = args.Str("fan_mode");
                p.FanMode = mode == "fixed" ? GpuFanMode.Fixed : mode == "curve" ? GpuFanMode.Curve : GpuFanMode.Auto;
            }
            else if (args.Has("fan_percent") && args.Has("fan_curve"))
                throw new McpToolException("Choose a fan mode when providing both a fixed speed and a curve");
            else if (args.Has("fan_percent")) p.FanMode = GpuFanMode.Fixed;
            else if (args.Has("fan_curve")) p.FanMode = GpuFanMode.Curve;
            if (args.Has("fan_percent")) p.FanFixed = args.Int("fan_percent");
            if (args.Has("fan_curve"))
            {
                var points = new List<GpuFanPoint>();
                foreach (string item in args.Str("fan_curve").Split(','))
                {
                    string[] pair = item.Trim().Split(':');
                    int t, s;
                    if (pair.Length != 2 || !int.TryParse(pair[0], NumberStyles.None, CultureInfo.InvariantCulture, out t)
                        || !int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out s) || t > 110 || s > 100)
                        throw new McpToolException("fan_curve must look like '40:30,60:50,85:100'");
                    points.Add(new GpuFanPoint(t, s));
                }
                if (points.Count < 2 || points.Count > GpuOcProfile.FanCurveMaxPoints) throw new McpToolException("fan_curve needs 2-8 points");
                p.FanCurve = points;
            }
        }

        private static object McpOcProfile(GpuOcProfile p)
        {
            if (p == null) return null;
            var curve = new List<object>();
            foreach (GpuFanPoint point in p.FanCurve) curve.Add(McpMap("tempC", point.TempC, "percent", point.Percent));
            object vf = null;
            if (p.VfCurve != null)
            {
                var points = new List<object>();
                foreach (GpuVfOffset point in p.VfCurve) points.Add(McpMap("mV", point.VoltageMv, "offsetMHz", point.OffsetMHz));
                vf = points;
            }
            return McpMap("core", p.Core, "mem", p.Mem, "power_percent", p.PowerPercent, "temp_limit", p.TempLimit, "locked_core", p.LockedCore,
                "voltage", p.Voltage, "curve", vf,
                "fan_mode", p.FanMode.ToString().ToLowerInvariant(), "fan_percent", p.FanFixed, "fan_curve", curve);
        }

        private static object McpCurveSummary(GpuOcCaps caps)
        {
            var points = new List<object>();
            int next = 0;
            foreach (GpuVfPoint point in caps.Curve)
            {
                if (point.VoltageMv < next) continue;
                points.Add(McpMap("mV", point.VoltageMv, "stockMHz", point.FreqMHz));
                next = (point.VoltageMv / 50 + 1) * 50;
            }
            return McpMap("points", caps.Curve.Length, "offsetMin", caps.CurveOffsetMin, "offsetMax", caps.CurveOffsetMax, "stock", points);
        }

        private static Dictionary<string, object> McpReadGpuOverclock()
        {
            GpuOcCaps caps = GpuOverclock.Caps;
            Dictionary<string, object> capabilities = null;
            Dictionary<string, object> telemetry = null;
            if (caps != null)
            {
                capabilities = McpMap("vendor", caps.Vendor.ToString().ToLowerInvariant(), "name", caps.Name,
                    "clockKind", caps.ClockKind == GpuClockKind.Offset ? "offset" : "absolute",
                    "core", caps.CoreSupported ? McpMap("min", caps.CoreMin, "max", caps.CoreMax) : null,
                    "mem", caps.MemSupported ? McpMap("min", caps.MemMin, "max", caps.MemMax) : null,
                    "power_percent", caps.PowerSupported ? McpMap("min", caps.PowerPercentMin, "max", caps.PowerPercentMax) : null,
                    "temp_limit", caps.TempSupported ? McpMap("min", caps.TempMin, "max", caps.TempMax, "current_default", caps.TempDefault) : null,
                    "locked_core", caps.LockSupported ? McpMap("min", caps.LockMin, "max", caps.LockMax) : null,
                    "voltage", caps.VoltageSupported ? McpMap("unit", caps.VoltageKind == GpuVoltageKind.Percent ? "percent" : "mV", "min", caps.VoltageMin, "max", caps.VoltageMax, "default", caps.VoltageDefault) : null,
                    "curve", caps.CurveSupported ? McpCurveSummary(caps) : null,
                    "fans", caps.FanSupported ? McpMap("count", caps.FanCount, "min", caps.FanMin, "max", caps.FanMax, "driverCurvePoints", caps.NativeFanCurvePoints) : null);
                var t = new GpuTelemetry();
                if (GpuOverclock.ReadTelemetry(t))
                    telemetry = McpMap("coreMHz", t.CoreMHz, "voltageMv", t.VoltageMv, "memMHz", t.MemMHz, "tempC", t.TempC, "powerW", Math.Round(t.PowerW, 1),
                        "loadPercent", t.LoadPercent, "fanPercent", t.FanPercent, "fanRpm", t.FanRpm, "vramUsedMb", t.VramUsedMb, "vramTotalMb", t.VramTotalMb);
                if (caps.PowerLimitReadOnly)
                {
                    capabilities["powerLimitReadOnly"] = true;
                    capabilities["defaultPowerLimitW"] = caps.PowerDefaultRaw / 1000.0;
                    if (telemetry != null && t.EnforcedPowerLimitW > 0) telemetry["enforcedPowerLimitW"] = t.EnforcedPowerLimitW;
                }
            }
            var slots = new List<object>();
            for (int i = 1; i <= GpuOverclock.SlotCount; i++)
            {
                bool occupied;
                GpuOcProfile profile = GpuOverclock.ReadSlot(i, out occupied);
                slots.Add(McpMap("slot", i, "name", occupied ? GpuOverclock.SlotName(i) : null,
                    "occupied", occupied, "profile", McpOcProfile(profile)));
            }
            int appliedSlot = GpuOverclock.AppliedSlot;
            return McpMap("available", caps != null, "unavailableReason", caps == null ? GpuOverclock.UnavailableReason : null,
                "capabilities", capabilities, "active", GpuOverclock.Active, "status", GpuOverclock.Status,
                "paused", GpuOverclock.SuspendReason.Length > 0 ? GpuOverclock.SuspendReason : null,
                "appliedProfile", McpOcProfile(GpuOverclock.ActiveProfile),
                "preferPavise", true, "priorityConfigurable", false, "priorityNotice", GpuOverclock.PriorityNotice,
                "applyAtStartup", GpuOverclock.ApplyAtStartup, "profile", McpOcProfile(GpuOverclock.Current),
                "activeSlot", appliedSlot > 0 ? (object)appliedSlot : null, "slots", slots, "telemetry", telemetry);
        }
    }
}
