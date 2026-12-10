using System;
using System.Diagnostics;
using System.Text;

namespace PaviseApp
{
    internal sealed class GameDisplayLease
    {
        internal const string JournalKey = "GameDisplayLeaseV1";
        internal delegate bool ReadJournal(out string value);

        internal static readonly GameDisplayLease Current = new GameDisplayLease(new WindowsGameDisplayPlatform(),
            delegate(out string value) { return Settings.TryLoadStr(JournalKey, out value); },
            value => Settings.SaveStrDurable(JournalKey, value), BootSessionIdentity.Read);

        private readonly object gate = new object();
        private readonly IGameDisplayPlatform platform;
        private readonly ReadJournal read;
        private readonly Func<string, bool> write;
        private readonly Func<string> readBoot;
        private readonly Func<long> clock;
        private string currentRequest;
        private long nextRecovery, nextDiscovery;
        private bool recoveryDeferred;

        internal GameDisplayLease(IGameDisplayPlatform platform, ReadJournal read, Func<string, bool> write,
            Func<string> readBoot, Func<long> clock = null)
        {
            this.platform = platform;
            this.read = read;
            this.write = write;
            this.readBoot = readBoot;
            this.clock = clock ?? Stopwatch.GetTimestamp;
        }

        internal bool HasResidue
        {
            get
            {
                string value;
                return !read(out value) || !string.IsNullOrEmpty(value);
            }
        }

        internal void Sync(string session, GameDisplayPolicy policy, IntPtr window, Func<bool> currentWindow)
        {
            lock (gate)
            {
                if (!policy.Enabled || window == IntPtr.Zero || !currentWindow())
                {
                    ReleaseLocked(false);
                    return;
                }

                long now = clock();
                if (now < nextDiscovery) return;
                nextDiscovery = now + Stopwatch.Frequency / 2;
                DisplayEndpoint endpoint;
                if (!platform.TryWindowTarget(window, out endpoint))
                {
                    ReleaseLocked(false);
                    return;
                }
                string request = session + "|" + policy.Signature + "|" + endpoint.Identity;
                if (string.Equals(currentRequest, request, StringComparison.OrdinalIgnoreCase)) return;

                if (!RestoreLocked(false) || !CanApply(window, currentWindow, endpoint)) return;
                var receipt = Prepare(policy, endpoint);
                if (receipt == null)
                {
                    currentRequest = request;
                    return;
                }
                currentRequest = request;
                bool applied = Apply(receipt, endpoint, window, currentWindow);
                if (applied)
                    Logger.Info(Lang.T("lib.display.log.applied"));
                else
                    RestoreLocked(true);
            }
        }

        private Receipt Prepare(GameDisplayPolicy policy, DisplayEndpoint endpoint)
        {
            string boot = readBoot();
            var receipt = new Receipt { Identity = endpoint.Identity, Boot = BootSessionIdentity.Valid(boot) ? boot : null };
            DisplayMode originalMode, desiredMode;
            if (receipt.Boot != null && policy.HasMode && platform.TryReadMode(endpoint, out originalMode)
                && policy.MatchMode(originalMode, platform.Modes(endpoint), out desiredMode) && !originalMode.Equals(desiredMode))
            {
                receipt.OriginalMode = originalMode;
                receipt.AppliedMode = desiredMode;
            }
            bool supported, enabled;
            if (policy.Hdr != GameDisplayPolicy.Unchanged && platform.TryReadHdr(endpoint, out supported, out enabled)
                && supported && enabled != (policy.Hdr == "on"))
            {
                receipt.OriginalHdr = enabled;
                receipt.AppliedHdr = !enabled;
            }
            return receipt.HasChanges ? receipt : null;
        }

        private bool Apply(Receipt receipt, DisplayEndpoint endpoint, IntPtr window, Func<bool> currentWindow)
        {
            // 驱动调用前先核对现场 再持久记录这一步
            var journal = new Receipt { Identity = receipt.Identity, Boot = receipt.Boot };
            Func<bool> prepareHdr = delegate
            {
                if (!CanApply(window, currentWindow, endpoint)) return false;
                journal.OriginalHdr = receipt.OriginalHdr;
                journal.AppliedHdr = receipt.AppliedHdr;
                return Save(journal.Encode());
            };
            Func<bool> prepareMode = delegate
            {
                if (!CanApply(window, currentWindow, endpoint)) return false;
                journal.OriginalMode = receipt.OriginalMode;
                journal.AppliedMode = receipt.AppliedMode;
                return Save(journal.Encode());
            };

            if (receipt.AppliedHdr == false && !platform.TrySwitchHdr(endpoint, true, false, prepareHdr)) return false;
            if (receipt.AppliedMode.HasValue
                && !platform.TrySwitchMode(endpoint, receipt.OriginalMode.Value, receipt.AppliedMode.Value, prepareMode)) return false;
            if (receipt.AppliedHdr == true && !platform.TrySwitchHdr(endpoint, false, true, prepareHdr)) return false;
            return true;
        }

        private bool CanApply(IntPtr window, Func<bool> currentWindow, DisplayEndpoint endpoint)
        {
            DisplayEndpoint live;
            return currentWindow() && platform.TryWindowTarget(window, out live)
                && string.Equals(endpoint.Identity, live.Identity, StringComparison.OrdinalIgnoreCase)
                && string.Equals(endpoint.Source, live.Source, StringComparison.OrdinalIgnoreCase);
        }

        internal bool Release()
        {
            lock (gate) return ReleaseLocked(false);
        }

        internal bool ReleaseForRecovery()
        {
            lock (gate)
            {
                bool complete = ReleaseLocked(false);
                if (!complete && recoveryDeferred) RecoveryAttemptTrace.DeferredFor(TimeSpan.FromSeconds(2));
                return complete;
            }
        }

        internal bool Restore()
        {
            lock (gate) return ReleaseLocked(true);
        }

        internal bool RestoreIfIdle()
        {
            lock (gate) return currentRequest != null || RestoreLocked(true);
        }

        private bool ReleaseLocked(bool immediate)
        {
            if (currentRequest != null)
            {
                currentRequest = null;
                nextDiscovery = 0;
            }
            return RestoreLocked(immediate);
        }

        private bool RestoreLocked(bool immediate)
        {
            recoveryDeferred = false;
            string raw;
            if (!read(out raw)) return false;
            if (string.IsNullOrEmpty(raw))
            {
                nextRecovery = 0;
                return true;
            }
            long now = clock();
            if (!immediate && now < nextRecovery)
            {
                recoveryDeferred = true;
                return false;
            }
            nextRecovery = now + 2 * Stopwatch.Frequency;

            Receipt receipt;
            if (!Receipt.TryDecode(raw, out receipt)) return false;
            bool update = false;
            IrqRebootState modeBoot = receipt.OriginalMode.HasValue
                ? BootSessionIdentity.Compare(receipt.Boot, readBoot()) : IrqRebootState.Unknown;
            if (receipt.OriginalMode.HasValue && modeBoot == IrqRebootState.Rebooted)
            {
                receipt.OriginalMode = receipt.AppliedMode = null;
                update = true;
            }
            if (receipt.HasChanges)
            {
                DisplayEndpoint target;
                if (platform.TryFindTarget(receipt.Identity, out target))
                {
                    // 先关 HDR 再还原模式 最后恢复原本开启的 HDR
                    if (receipt.OriginalHdr == false) update |= RestoreHdr(receipt, target);
                    if (receipt.OriginalMode.HasValue)
                    {
                        if (modeBoot == IrqRebootState.AwaitingReboot) update |= RestoreMode(receipt, target);
                        else recoveryDeferred = true;
                    }
                    if (receipt.OriginalHdr == true) update |= RestoreHdr(receipt, target);
                }
                else
                {
                    // 目标被拔出或变成镜像时保留回执 等待原目标重新出现
                    recoveryDeferred = true;
                }
            }
            if (!update) return false;
            bool residue = receipt.HasChanges;
            return Save(residue ? receipt.Encode() : "") && !residue;
        }

        private bool RestoreMode(Receipt receipt, DisplayEndpoint target)
        {
            DisplayMode current;
            if (!platform.TryFindTarget(receipt.Identity, out target) || !platform.TryReadMode(target, out current)) return false;
            DisplayMode original = receipt.OriginalMode.Value;
            DisplayMode applied = receipt.AppliedMode.Value;
            if (current.Equals(applied)
                && (!platform.TrySwitchMode(target, applied, original, null) || !platform.TryFindTarget(receipt.Identity, out target)
                    || !platform.TryReadMode(target, out current) || !current.Equals(original))) return false;
            if (!current.Equals(original))
                Logger.Info(Lang.T("lib.display.log.external"));
            receipt.OriginalMode = receipt.AppliedMode = null;
            return true;
        }

        private bool RestoreHdr(Receipt receipt, DisplayEndpoint target)
        {
            bool supported, current;
            if (!platform.TryFindTarget(receipt.Identity, out target) || !platform.TryReadHdr(target, out supported, out current)
                || !supported) return false;
            bool original = receipt.OriginalHdr.Value;
            if (current != original && (!platform.TrySwitchHdr(target, receipt.AppliedHdr.Value, original, null)
                || !platform.TryFindTarget(receipt.Identity, out target) || !platform.TryReadHdr(target, out supported, out current)
                || !supported || current != original)) return false;
            receipt.OriginalHdr = receipt.AppliedHdr = null;
            return true;
        }

        private bool Save(string value)
        {
            string verified;
            return write(value) && read(out verified) && string.Equals(value, verified, StringComparison.Ordinal);
        }

        internal GameDisplayCapabilities Capabilities(IntPtr window, Func<bool> currentWindow)
        {
            lock (gate)
            {
                var result = new GameDisplayCapabilities();
                if (window == IntPtr.Zero || !currentWindow()) return result;
                DisplayEndpoint target;
                if (!platform.TryWindowTarget(window, out target))
                {
                    result.State = "unavailable";
                    return result;
                }
                result.State = "available";
                result.Monitor = target.Name;
                DisplayMode current;
                if (platform.TryReadMode(target, out current))
                {
                    result.CurrentResolution = current.Dimensions;
                    result.CurrentRefresh = current.Refresh;
                    result.Include(current);
                    foreach (DisplayMode mode in platform.Modes(target))
                        if (mode.Compatible(current)) result.Include(mode);
                }
                bool supported, on;
                if (platform.TryReadHdr(target, out supported, out on))
                {
                    result.HdrSupported = supported;
                    if (supported) result.HdrEnabled = on;
                }
                DisplayEndpoint verified;
                return currentWindow() && platform.TryWindowTarget(window, out verified)
                    && string.Equals(target.Identity, verified.Identity, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(target.Source, verified.Source, StringComparison.OrdinalIgnoreCase) ? result : new GameDisplayCapabilities();
            }
        }

        private sealed class Receipt
        {
            internal string Identity, Boot;
            internal DisplayMode? OriginalMode, AppliedMode;
            internal bool? OriginalHdr, AppliedHdr;
            internal bool HasChanges { get { return OriginalMode.HasValue || OriginalHdr.HasValue; } }

            internal string Encode()
            {
                return string.Join("|", new[]
                {
                    "1", Convert.ToBase64String(Encoding.UTF8.GetBytes(Identity)), Boot ?? "",
                    OriginalMode.HasValue ? OriginalMode.Value.Encode() : "", AppliedMode.HasValue ? AppliedMode.Value.Encode() : "",
                    OriginalHdr.HasValue ? OriginalHdr.Value ? "1" : "0" : ""
                });
            }

            internal static bool TryDecode(string value, out Receipt receipt)
            {
                receipt = null;
                if (value.Length > 2048) return false;
                string[] parts = value.Split('|');
                if (parts.Length != 6 || parts[0] != "1" || (parts[2].Length > 0 && !BootSessionIdentity.Valid(parts[2])))
                    return false;
                try
                {
                    var decoded = new Receipt
                    {
                        Identity = new UTF8Encoding(false, true).GetString(Convert.FromBase64String(parts[1])),
                        Boot = parts[2]
                    };
                    if (string.IsNullOrWhiteSpace(decoded.Identity) || decoded.Identity.IndexOf('\0') >= 0) return false;
                    if (parts[3].Length != 0 || parts[4].Length != 0)
                    {
                        DisplayMode original, applied;
                        if (!DisplayMode.TryDecode(parts[3], out original) || !DisplayMode.TryDecode(parts[4], out applied)
                            || !original.Compatible(applied) || original.Equals(applied)) return false;
                        decoded.OriginalMode = original;
                        decoded.AppliedMode = applied;
                    }
                    if (parts[5].Length != 0)
                    {
                        if (parts[5] != "0" && parts[5] != "1") return false;
                        decoded.OriginalHdr = parts[5] == "1";
                        decoded.AppliedHdr = !decoded.OriginalHdr.Value;
                    }
                    if (!decoded.HasChanges) return false;
                    receipt = decoded;
                    return true;
                }
                catch (ArgumentException) { return false; }
                catch (FormatException) { return false; }
            }
        }
    }
}
