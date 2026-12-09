using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    internal static class GameDisplayLease
    {
        internal const string JournalKey = "PrevGameDisplayV1";

        private static readonly object sync = new object();
        private static readonly IDisplayPlatform nativePlatform = new NativeDisplayPlatform();
        private static string lastAppliedSignature;
        private static string lastFailedSignature;
        private static int lastAppliedGeneration;

        internal static IDisplayPlatform PlatformForTest;
        internal static Func<string> BootSessionForTest;

        private static IDisplayPlatform Platform
        {
            get { return PlatformForTest ?? nativePlatform; }
        }

        internal static void ResetForTest()
        {
            lock (sync)
            {
                lastAppliedSignature = null;
                lastFailedSignature = null;
                lastAppliedGeneration = 0;
            }
        }

        internal static bool HasResidue
        {
            get
            {
                string raw;
                if (!Settings.TryLoadStr(JournalKey, out raw))
                {
                    return true;
                }
                return !string.IsNullOrEmpty(raw);
            }
        }

        internal static bool IsActive
        {
            get { return HasResidue; }
        }

        internal static void ApplyForWindow(string profileId, GameDisplayPolicy policy, IntPtr gameHwnd)
        {
            lock (sync)
            {
                if (policy == null || policy.IsUnchanged || gameHwnd == IntPtr.Zero)
                {
                    lastFailedSignature = null;
                    RestoreLocked(false);
                    return;
                }

                string targetDevice;
                if (!Platform.TryGetMonitorDeviceForWindow(gameHwnd, out targetDevice) || string.IsNullOrEmpty(targetDevice))
                {
                    return;
                }

                string sig = (profileId ?? "") + "|" + targetDevice.ToUpperInvariant() + "|" + policy.IdentityKey;
                int currentGen = Settings.MutationGeneration;

                GameDisplayJournal existing;
                bool rawPresent;
                if (!TryLoadJournal(out existing, out rawPresent))
                {
                    if (rawPresent)
                    {
                        ClearJournal();
                    }
                    else
                    {
                        return;
                    }
                }

                if (existing != null)
                {
                    if (!string.Equals(existing.DeviceName, targetDevice, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!RestoreJournalLocked(existing, false))
                        {
                            return;
                        }
                        existing = null;
                    }
                    else if (string.Equals(lastAppliedSignature, sig, StringComparison.Ordinal)
                        && lastAppliedGeneration == currentGen)
                    {
                        return;
                    }
                }

                if (existing == null && string.Equals(lastFailedSignature, sig, StringComparison.Ordinal))
                {
                    return;
                }

                if (existing != null)
                {
                    ReconfigureActiveJournalLocked(existing, policy, sig);
                    return;
                }

                ApplyFreshJournalLocked(targetDevice, policy, sig);
            }
        }

        internal static bool RestoreIfActive()
        {
            lock (sync)
            {
                lastAppliedSignature = null;
                lastFailedSignature = null;
                lastAppliedGeneration = 0;
                if (!HasResidue)
                {
                    return true;
                }
                return RestoreLocked(false);
            }
        }

        internal static bool Restore()
        {
            lock (sync)
            {
                lastAppliedSignature = null;
                lastFailedSignature = null;
                lastAppliedGeneration = 0;
                return RestoreLocked(false);
            }
        }

        internal static bool HealFromCrash()
        {
            lock (sync)
            {
                lastAppliedSignature = null;
                lastFailedSignature = null;
                lastAppliedGeneration = 0;
                if (!HasResidue)
                {
                    return true;
                }
                return RestoreLocked(true);
            }
        }

        internal static int[] SupportedRefreshRates()
        {
            HashSet<int> set = new HashSet<int>();
            string[] devices = Platform.GetActiveDisplayDevices();
            if (devices != null)
            {
                foreach (string device in devices)
                {
                    if (string.IsNullOrEmpty(device)) continue;
                    GameDisplayMode[] modes = Platform.EnumerateModes(device);
                    if (modes == null) continue;
                    foreach (GameDisplayMode mode in modes)
                    {
                        int norm = NormalizeDisplayRateLabel(mode.RefreshHz);
                        if (norm >= GameDisplayPolicy.MinRefreshHz && norm <= GameDisplayPolicy.MaxRefreshHz)
                        {
                            set.Add(norm);
                        }
                    }
                }
            }
            List<int> list = new List<int>(set);
            list.Sort();
            return list.ToArray();
        }

        internal static string[] SupportedResolutions()
        {
            Dictionary<string, long> bestOrder = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            string[] devices = Platform.GetActiveDisplayDevices();
            if (devices != null)
            {
                foreach (string device in devices)
                {
                    if (string.IsNullOrEmpty(device)) continue;
                    GameDisplayMode current;
                    bool hasCurrent = Platform.TryReadCurrentMode(device, out current);
                    GameDisplayMode[] modes = Platform.EnumerateModes(device);
                    if (modes == null) continue;
                    foreach (GameDisplayMode mode in modes)
                    {
                        if (hasCurrent && mode.DisplayOrientation != current.DisplayOrientation)
                        {
                            continue;
                        }
                        if (mode.Width < GameDisplayPolicy.MinDimension || mode.Height < GameDisplayPolicy.MinDimension)
                        {
                            continue;
                        }
                        string key = mode.Width.ToString(System.Globalization.CultureInfo.InvariantCulture)
                            + "x"
                            + mode.Height.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        long area = ((long)mode.Width << 20) + (long)mode.Height;
                        if (!bestOrder.ContainsKey(key))
                        {
                            bestOrder[key] = area;
                        }
                    }
                }
            }
            List<KeyValuePair<string, long>> entries = new List<KeyValuePair<string, long>>(bestOrder);
            entries.Sort(delegate(KeyValuePair<string, long> a, KeyValuePair<string, long> b)
            {
                return b.Value.CompareTo(a.Value);
            });
            string[] result = new string[entries.Count];
            for (int i = 0; i < entries.Count; i++)
            {
                result[i] = entries[i].Key;
            }
            return result;
        }

        internal static bool AnyDisplaySupportsHdr()
        {
            string[] devices = Platform.GetActiveDisplayDevices();
            if (devices == null) return false;
            foreach (string device in devices)
            {
                if (string.IsNullOrEmpty(device)) continue;
                bool supported, enabled;
                if (Platform.TryQueryHdr(device, out supported, out enabled) && supported)
                {
                    return true;
                }
            }
            return false;
        }

        internal static bool FindMatchingMode(GameDisplayMode[] modes, GameDisplayMode current, GameDisplayPolicy policy, out GameDisplayMode chosen)
        {
            chosen = default(GameDisplayMode);
            if (modes == null || modes.Length == 0 || policy == null) return false;

            int targetW = policy.HasResolution ? policy.Width : current.Width;
            int targetH = policy.HasResolution ? policy.Height : current.Height;
            if (targetW <= 0 || targetH <= 0) return false;

            List<GameDisplayMode> candidates = new List<GameDisplayMode>();
            foreach (GameDisplayMode m in modes)
            {
                if (m.Width != targetW || m.Height != targetH) continue;
                if (m.DisplayOrientation != current.DisplayOrientation) continue;
                if (current.BitsPerPel >= 24 && m.BitsPerPel > 0 && m.BitsPerPel < 24) continue;
                candidates.Add(m);
            }
            if (candidates.Count == 0) return false;

            int desiredHz = policy.RefreshHz > 0 ? policy.RefreshHz : current.RefreshHz;
            if (policy.RefreshHz > 0)
            {
                GameDisplayMode exact;
                if (TryPickBestRateVariant(candidates, current, desiredHz, out exact))
                {
                    chosen = exact;
                    return true;
                }
                if (desiredHz >= 24 && TryPickBestRateVariant(candidates, current, desiredHz - 1, out exact))
                {
                    chosen = exact;
                    return true;
                }
                return false;
            }

            GameDisplayMode resMatch;
            if (desiredHz > 0 && TryPickBestRateVariant(candidates, current, desiredHz, out resMatch))
            {
                chosen = resMatch;
                return true;
            }
            if (desiredHz >= 24 && TryPickBestRateVariant(candidates, current, desiredHz - 1, out resMatch))
            {
                chosen = resMatch;
                return true;
            }

            // Pick highest rate <= current.RefreshHz, else highest available.
            int bestUnder = -1;
            int bestOverall = -1;
            foreach (GameDisplayMode m in candidates)
            {
                if (desiredHz > 0 && m.RefreshHz <= desiredHz && m.RefreshHz > bestUnder)
                {
                    bestUnder = m.RefreshHz;
                }
                if (m.RefreshHz > bestOverall)
                {
                    bestOverall = m.RefreshHz;
                }
            }
            int pickedHz = bestUnder > 0 ? bestUnder : bestOverall;
            return TryPickBestRateVariant(candidates, current, pickedHz, out chosen);
        }

        private static bool TryPickBestRateVariant(List<GameDisplayMode> candidates, GameDisplayMode current, int hz, out GameDisplayMode chosen)
        {
            chosen = default(GameDisplayMode);
            bool found = false;
            int bestScore = int.MinValue;
            foreach (GameDisplayMode m in candidates)
            {
                if (m.RefreshHz != hz) continue;
                int score = 0;
                if (m.BitsPerPel == current.BitsPerPel) score += 4;
                if (m.DisplayFixedOutput == current.DisplayFixedOutput) score += 2;
                if (m.DisplayFlags == current.DisplayFlags) score += 1;
                if (!found || score > bestScore)
                {
                    chosen = m;
                    bestScore = score;
                    found = true;
                }
            }
            return found;
        }

        private static void ApplyFreshJournalLocked(string targetDevice, GameDisplayPolicy policy, string sig)
        {
            GameDisplayMode currentMode;
            if (!Platform.TryReadCurrentMode(targetDevice, out currentMode))
            {
                lastFailedSignature = sig;
                return;
            }

            bool wantMode = policy.RefreshHz > 0 || policy.HasResolution;
            bool needModeApply = false;
            GameDisplayMode chosenMode = currentMode;
            bool modeMatchMissing = false;
            if (wantMode)
            {
                GameDisplayMode[] modes = Platform.EnumerateModes(targetDevice);
                if (FindMatchingMode(modes, currentMode, policy, out chosenMode))
                {
                    needModeApply = !chosenMode.SameGeometryAndRate(currentMode);
                }
                else
                {
                    modeMatchMissing = true;
                    Logger.Info("Display policy mode unavailable on " + targetDevice + ": " + policy.IdentityKey);
                }
            }

            bool hdrSupported = false;
            bool currentHdr = false;
            bool needHdrApply = false;
            bool wantHdr = false;
            if (policy.Hdr != GameDisplayHdrMode.Unchanged)
            {
                wantHdr = policy.Hdr == GameDisplayHdrMode.On;
                if (Platform.TryQueryHdr(targetDevice, out hdrSupported, out currentHdr))
                {
                    needHdrApply = hdrSupported && (wantHdr != currentHdr);
                }
            }
            else
            {
                Platform.TryQueryHdr(targetDevice, out hdrSupported, out currentHdr);
            }

            if (!needModeApply && !needHdrApply)
            {
                if (modeMatchMissing)
                {
                    lastFailedSignature = sig;
                }
                else
                {
                    lastAppliedSignature = sig;
                    lastAppliedGeneration = Settings.MutationGeneration;
                    lastFailedSignature = null;
                }
                return;
            }

            GameDisplayJournal journal = new GameDisplayJournal
            {
                DeviceName = targetDevice,
                Width = currentMode.Width,
                Height = currentMode.Height,
                RefreshHz = currentMode.RefreshHz,
                BitsPerPel = currentMode.BitsPerPel > 0 ? currentMode.BitsPerPel : 32,
                DisplayOrientation = currentMode.DisplayOrientation,
                DisplayFixedOutput = currentMode.DisplayFixedOutput,
                HdrSupported = hdrSupported,
                OriginalHdrEnabled = currentHdr,
                BootSession = ReadBootSession(),
                TouchedMode = needModeApply,
                TouchedHdr = needHdrApply,
                AppliedWidth = needModeApply ? chosenMode.Width : currentMode.Width,
                AppliedHeight = needModeApply ? chosenMode.Height : currentMode.Height,
                AppliedRefreshHz = needModeApply ? chosenMode.RefreshHz : currentMode.RefreshHz,
                AppliedHdrEnabled = needHdrApply ? wantHdr : currentHdr
            };

            // Persist recovery journal before changing any display state.
            if (!SaveJournalDurable(journal))
            {
                lastFailedSignature = sig;
                return;
            }

            bool disableHdrFirst = needHdrApply && !wantHdr;
            bool hdrAttempted = false;
            if (disableHdrFirst)
            {
                hdrAttempted = true;
                if (!Platform.TrySetHdr(targetDevice, false))
                {
                    journal.TouchedHdr = false;
                    journal.AppliedHdrEnabled = journal.OriginalHdrEnabled;
                }
            }

            if (needModeApply)
            {
                if (!Platform.TryApplyMode(targetDevice, chosenMode, true))
                {
                    journal.TouchedMode = false;
                    journal.AppliedWidth = journal.Width;
                    journal.AppliedHeight = journal.Height;
                    journal.AppliedRefreshHz = journal.RefreshHz;
                }
            }

            if (needHdrApply && !hdrAttempted)
            {
                if (!Platform.TrySetHdr(targetDevice, wantHdr))
                {
                    journal.TouchedHdr = false;
                    journal.AppliedHdrEnabled = journal.OriginalHdrEnabled;
                }
            }

            if (!journal.TouchedMode && !journal.TouchedHdr)
            {
                ClearJournal();
                lastFailedSignature = sig;
                Logger.Info("Display policy apply skipped or rejected on " + targetDevice + ": " + policy.IdentityKey);
                return;
            }

            if (journal.TouchedMode != needModeApply || journal.TouchedHdr != needHdrApply)
            {
                SaveJournalDurable(journal);
            }

            lastAppliedSignature = sig;
            lastAppliedGeneration = Settings.MutationGeneration;
            lastFailedSignature = null;
            Logger.Info("Applied transient game display profile on " + targetDevice
                + ": " + journal.AppliedWidth + "x" + journal.AppliedHeight + "@" + journal.AppliedRefreshHz + "Hz"
                + (journal.TouchedHdr ? (", HDR=" + (journal.AppliedHdrEnabled ? "on" : "off")) : ""));
        }

        private static void ReconfigureActiveJournalLocked(GameDisplayJournal existing, GameDisplayPolicy policy, string sig)
        {
            GameDisplayMode currentMode;
            if (!Platform.TryReadCurrentMode(existing.DeviceName, out currentMode))
            {
                return;
            }

            GameDisplayMode origMode = BuildOriginalMode(existing);
            bool wantMode = policy.RefreshHz > 0 || policy.HasResolution;
            bool needModeSet = false;
            bool newTouchedMode = existing.TouchedMode;
            GameDisplayMode targetMode = currentMode;

            if (!wantMode)
            {
                if (existing.TouchedMode)
                {
                    GameDisplayMode prevApplied = BuildAppliedMode(existing);
                    if (currentMode.SameGeometryAndRate(origMode))
                    {
                        newTouchedMode = false;
                    }
                    else if (currentMode.SameGeometryAndRate(prevApplied))
                    {
                        targetMode = origMode;
                        needModeSet = true;
                        newTouchedMode = false;
                    }
                    else
                    {
                        // User altered mode externally; drop Pavise mode ownership.
                        newTouchedMode = false;
                    }
                }
            }
            else
            {
                GameDisplayMode[] modes = Platform.EnumerateModes(existing.DeviceName);
                GameDisplayMode matched;
                if (FindMatchingMode(modes, origMode, policy, out matched))
                {
                    needModeSet = !matched.SameGeometryAndRate(currentMode);
                    targetMode = matched;
                    newTouchedMode = !matched.SameGeometryAndRate(origMode);
                }
            }

            bool hdrSupported, liveHdr;
            bool queriedHdr = Platform.TryQueryHdr(existing.DeviceName, out hdrSupported, out liveHdr);
            bool needHdrSet = false;
            bool wantHdrValue = liveHdr;
            bool newTouchedHdr = existing.TouchedHdr;

            if (policy.Hdr == GameDisplayHdrMode.Unchanged)
            {
                if (existing.TouchedHdr && queriedHdr && hdrSupported)
                {
                    if (liveHdr == existing.OriginalHdrEnabled)
                    {
                        newTouchedHdr = false;
                    }
                    else if (liveHdr == existing.AppliedHdrEnabled)
                    {
                        needHdrSet = true;
                        wantHdrValue = existing.OriginalHdrEnabled;
                        newTouchedHdr = false;
                    }
                    else
                    {
                        newTouchedHdr = false;
                    }
                }
                else
                {
                    newTouchedHdr = false;
                }
            }
            else if (queriedHdr && hdrSupported)
            {
                bool targetHdr = policy.Hdr == GameDisplayHdrMode.On;
                needHdrSet = liveHdr != targetHdr;
                wantHdrValue = targetHdr;
                newTouchedHdr = targetHdr != existing.OriginalHdrEnabled;
            }

            if (!needModeSet && !needHdrSet)
            {
                existing.TouchedMode = newTouchedMode;
                existing.TouchedHdr = newTouchedHdr;
                if (!existing.TouchedMode && !existing.TouchedHdr)
                {
                    ClearJournal();
                }
                else
                {
                    SaveJournalDurable(existing);
                }
                lastAppliedSignature = sig;
                lastAppliedGeneration = Settings.MutationGeneration;
                return;
            }

            GameDisplayJournal next = new GameDisplayJournal
            {
                DeviceName = existing.DeviceName,
                Width = existing.Width,
                Height = existing.Height,
                RefreshHz = existing.RefreshHz,
                BitsPerPel = existing.BitsPerPel,
                DisplayOrientation = existing.DisplayOrientation,
                DisplayFixedOutput = existing.DisplayFixedOutput,
                HdrSupported = existing.HdrSupported,
                OriginalHdrEnabled = existing.OriginalHdrEnabled,
                BootSession = existing.BootSession,
                TouchedMode = newTouchedMode || existing.TouchedMode,
                TouchedHdr = newTouchedHdr || existing.TouchedHdr,
                AppliedWidth = needModeSet ? targetMode.Width : (newTouchedMode ? existing.AppliedWidth : existing.Width),
                AppliedHeight = needModeSet ? targetMode.Height : (newTouchedMode ? existing.AppliedHeight : existing.Height),
                AppliedRefreshHz = needModeSet ? targetMode.RefreshHz : (newTouchedMode ? existing.AppliedRefreshHz : existing.RefreshHz),
                AppliedHdrEnabled = needHdrSet ? wantHdrValue : (newTouchedHdr ? existing.AppliedHdrEnabled : existing.OriginalHdrEnabled)
            };

            if (!SaveJournalDurable(next))
            {
                return;
            }

            bool modeOk = !needModeSet || Platform.TryApplyMode(existing.DeviceName, targetMode, newTouchedMode);
            bool hdrOk = !needHdrSet || Platform.TrySetHdr(existing.DeviceName, wantHdrValue);

            next.TouchedMode = modeOk ? newTouchedMode : existing.TouchedMode;
            next.TouchedHdr = hdrOk ? newTouchedHdr : existing.TouchedHdr;
            if (!modeOk)
            {
                next.AppliedWidth = existing.AppliedWidth;
                next.AppliedHeight = existing.AppliedHeight;
                next.AppliedRefreshHz = existing.AppliedRefreshHz;
            }
            if (!hdrOk)
            {
                next.AppliedHdrEnabled = existing.AppliedHdrEnabled;
            }

            if (!next.TouchedMode && !next.TouchedHdr)
            {
                ClearJournal();
            }
            else
            {
                SaveJournalDurable(next);
            }

            if (modeOk && hdrOk)
            {
                lastAppliedSignature = sig;
                lastAppliedGeneration = Settings.MutationGeneration;
            }
        }

        private static bool RestoreLocked(bool crashedOnBoot)
        {
            GameDisplayJournal journal;
            bool rawPresent;
            if (!TryLoadJournal(out journal, out rawPresent))
            {
                if (rawPresent)
                {
                    ClearJournal();
                    return true;
                }
                return false;
            }
            if (journal == null)
            {
                return true;
            }
            return RestoreJournalLocked(journal, crashedOnBoot);
        }

        private static bool RestoreJournalLocked(GameDisplayJournal journal, bool crashedOnBoot)
        {
            if (journal == null) return true;

            if (!Platform.IsDeviceAttached(journal.DeviceName))
            {
                Logger.Info("Display device detached before restore; clearing display journal for " + journal.DeviceName);
                ClearJournal();
                return true;
            }

            IrqRebootState bootState = BootSessionIdentity.Compare(journal.BootSession, ReadBootSession());
            bool skipModeDueToReboot = bootState == IrqRebootState.Rebooted;
            if (skipModeDueToReboot && journal.TouchedMode)
            {
                Logger.Info("Skipping transient mode restore after reboot for " + journal.DeviceName);
                journal.TouchedMode = false;
            }

            bool restoreHdrFirst = journal.TouchedHdr && !journal.OriginalHdrEnabled;
            bool hdrHandled = true;
            bool modeHandled = true;

            if (restoreHdrFirst)
            {
                hdrHandled = RestoreHdrComponent(journal);
            }

            if (journal.TouchedMode)
            {
                modeHandled = RestoreModeComponent(journal, crashedOnBoot && bootState == IrqRebootState.Unknown);
            }

            if (journal.TouchedHdr && !restoreHdrFirst)
            {
                hdrHandled = RestoreHdrComponent(journal);
            }

            if (modeHandled) journal.TouchedMode = false;
            if (hdrHandled) journal.TouchedHdr = false;

            if (!journal.TouchedMode && !journal.TouchedHdr)
            {
                ClearJournal();
                return true;
            }

            SaveJournalDurable(journal);
            return false;
        }

        private static bool RestoreModeComponent(GameDisplayJournal journal, bool unknownBootAfterCrash)
        {
            GameDisplayMode liveMode;
            if (!Platform.TryReadCurrentMode(journal.DeviceName, out liveMode))
            {
                return false;
            }

            GameDisplayMode origMode = BuildOriginalMode(journal);
            if (liveMode.SameGeometryAndRate(origMode))
            {
                return true;
            }

            GameDisplayMode appliedMode = BuildAppliedMode(journal);
            if (!liveMode.SameGeometryAndRate(appliedMode))
            {
                Logger.Info("Display mode changed externally on " + journal.DeviceName + "; skipping restore");
                return true;
            }

            if (unknownBootAfterCrash)
            {
                // Even if boot identity was unavailable, liveMode matches appliedMode, so restore is safe.
            }

            // Never pass CDS_UPDATEREGISTRY when restoring.
            if (!Platform.TryApplyMode(journal.DeviceName, origMode, false))
            {
                Logger.Info("Display mode restore failed on " + journal.DeviceName);
                return false;
            }

            Logger.Info("Restored desktop display mode on " + journal.DeviceName
                + ": " + origMode.Width + "x" + origMode.Height + "@" + origMode.RefreshHz + "Hz");
            return true;
        }

        private static bool RestoreHdrComponent(GameDisplayJournal journal)
        {
            if (!journal.TouchedHdr || !journal.HdrSupported)
            {
                return true;
            }

            bool hdrSupported, liveHdr;
            if (!Platform.TryQueryHdr(journal.DeviceName, out hdrSupported, out liveHdr))
            {
                return false;
            }
            if (!hdrSupported)
            {
                return true;
            }
            if (liveHdr == journal.OriginalHdrEnabled)
            {
                return true;
            }
            if (liveHdr != journal.AppliedHdrEnabled)
            {
                Logger.Info("HDR state changed externally on " + journal.DeviceName + "; skipping restore");
                return true;
            }

            if (!Platform.TrySetHdr(journal.DeviceName, journal.OriginalHdrEnabled))
            {
                Logger.Info("HDR restore failed on " + journal.DeviceName);
                return false;
            }

            Logger.Info("Restored desktop HDR on " + journal.DeviceName + ": " + (journal.OriginalHdrEnabled ? "on" : "off"));
            return true;
        }

        private static GameDisplayMode BuildOriginalMode(GameDisplayJournal journal)
        {
            return new GameDisplayMode
            {
                Width = journal.Width,
                Height = journal.Height,
                RefreshHz = journal.RefreshHz,
                BitsPerPel = journal.BitsPerPel > 0 ? journal.BitsPerPel : 32,
                DisplayOrientation = journal.DisplayOrientation,
                DisplayFixedOutput = journal.DisplayFixedOutput
            };
        }

        private static GameDisplayMode BuildAppliedMode(GameDisplayJournal journal)
        {
            return new GameDisplayMode
            {
                Width = journal.AppliedWidth,
                Height = journal.AppliedHeight,
                RefreshHz = journal.AppliedRefreshHz,
                BitsPerPel = journal.BitsPerPel > 0 ? journal.BitsPerPel : 32,
                DisplayOrientation = journal.DisplayOrientation,
                DisplayFixedOutput = journal.DisplayFixedOutput
            };
        }

        private static int NormalizeDisplayRateLabel(int hz)
        {
            switch (hz)
            {
                case 23: return 24;
                case 29: return 30;
                case 47: return 48;
                case 59: return 60;
                case 71: return 72;
                case 119: return 120;
                case 143: return 144;
                case 164: return 165;
                case 179: return 180;
                case 239: return 240;
                case 299: return 300;
                case 359: return 360;
                case 479: return 480;
                case 539: return 540;
                default: return hz;
            }
        }

        private static string ReadBootSession()
        {
            if (BootSessionForTest != null)
            {
                return BootSessionForTest() ?? "";
            }
            return BootSessionIdentity.Read() ?? "";
        }

        private static bool TryLoadJournal(out GameDisplayJournal journal, out bool rawPresent)
        {
            journal = null;
            rawPresent = false;
            string raw;
            if (!Settings.TryLoadStr(JournalKey, out raw))
            {
                return false;
            }
            if (string.IsNullOrEmpty(raw))
            {
                return true;
            }
            rawPresent = true;
            return GameDisplayJournal.TryParse(raw, out journal);
        }

        private static bool SaveJournalDurable(GameDisplayJournal journal)
        {
            string encoded = journal.Serialize();
            string verify;
            return Settings.SaveStrDurable(JournalKey, encoded)
                && Settings.TryLoadStr(JournalKey, out verify)
                && string.Equals(verify, encoded, StringComparison.Ordinal);
        }

        private static void ClearJournal()
        {
            Settings.SaveStrDurable(JournalKey, "");
        }
    }

    internal sealed class NativeDisplayPlatform : IDisplayPlatform
    {
        private const uint MONITOR_DEFAULTTONEAREST = 2u;
        private const int ENUM_CURRENT_SETTINGS = -1;
        private const uint CDS_FULLSCREEN = 4u;
        private const int DISP_CHANGE_SUCCESSFUL = 0;

        private const uint DM_DISPLAYORIENTATION = 0x00000080u;
        private const uint DM_BITSPERPEL = 0x00040000u;
        private const uint DM_PELSWIDTH = 0x00080000u;
        private const uint DM_PELSHEIGHT = 0x00100000u;
        private const uint DM_DISPLAYFLAGS = 0x00200000u;
        private const uint DM_DISPLAYFREQUENCY = 0x00400000u;
        private const uint DM_DISPLAYFIXEDOUTPUT = 0x20000000u;

        private const uint DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x00000001u;

        private const uint QDC_ONLY_ACTIVE_PATHS = 2u;
        private const uint DISPLAYCONFIG_PATH_ACTIVE = 1u;
        private const uint DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME = 1u;
        private const uint DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO = 9u;
        private const uint DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE = 10u;
        private const uint DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2 = 15u;
        private const uint DISPLAYCONFIG_DEVICE_INFO_SET_HDR_STATE = 16u;
        private const int ERROR_SUCCESS = 0;
        private const int ERROR_INSUFFICIENT_BUFFER = 122;

        public bool TryGetMonitorDeviceForWindow(IntPtr hwnd, out string deviceName)
        {
            deviceName = null;
            if (hwnd == IntPtr.Zero) return false;
            try
            {
                IntPtr hMon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                if (hMon == IntPtr.Zero) return false;
                MONITORINFOEXW mi = new MONITORINFOEXW();
                mi.cbSize = (uint)Marshal.SizeOf(typeof(MONITORINFOEXW));
                if (!GetMonitorInfoW(hMon, ref mi)) return false;
                deviceName = CleanString(mi.szDevice);
                return !string.IsNullOrEmpty(deviceName);
            }
            catch
            {
                return false;
            }
        }

        public bool TryReadCurrentMode(string deviceName, out GameDisplayMode mode)
        {
            mode = default(GameDisplayMode);
            if (string.IsNullOrEmpty(deviceName)) return false;
            try
            {
                DEVMODEW dm = NewDevMode();
                if (!EnumDisplaySettingsExW(deviceName, ENUM_CURRENT_SETTINGS, ref dm, 0u))
                {
                    return false;
                }
                mode = FromDevMode(dm);
                return mode.Width > 0 && mode.Height > 0 && mode.RefreshHz > 0;
            }
            catch
            {
                return false;
            }
        }

        public GameDisplayMode[] EnumerateModes(string deviceName)
        {
            List<GameDisplayMode> list = new List<GameDisplayMode>();
            if (string.IsNullOrEmpty(deviceName)) return list.ToArray();
            try
            {
                for (int i = 0; i < 4096; i++)
                {
                    DEVMODEW dm = NewDevMode();
                    if (!EnumDisplaySettingsExW(deviceName, i, ref dm, 0u))
                    {
                        break;
                    }
                    GameDisplayMode mode = FromDevMode(dm);
                    if (mode.Width > 0 && mode.Height > 0 && mode.RefreshHz > 0)
                    {
                        list.Add(mode);
                    }
                }
            }
            catch
            {
            }
            return list.ToArray();
        }

        public bool TryApplyMode(string deviceName, GameDisplayMode mode, bool transientFullscreen)
        {
            if (string.IsNullOrEmpty(deviceName) || mode.Width <= 0 || mode.Height <= 0 || mode.RefreshHz <= 0)
            {
                return false;
            }
            try
            {
                DEVMODEW dm = NewDevMode();
                if (!EnumDisplaySettingsExW(deviceName, ENUM_CURRENT_SETTINGS, ref dm, 0u))
                {
                    dm = NewDevMode();
                }

                dm.dmPelsWidth = (uint)mode.Width;
                dm.dmPelsHeight = (uint)mode.Height;
                dm.dmDisplayFrequency = (uint)mode.RefreshHz;
                dm.dmFields |= DM_PELSWIDTH | DM_PELSHEIGHT | DM_DISPLAYFREQUENCY;

                if (mode.BitsPerPel > 0)
                {
                    dm.dmBitsPerPel = (uint)mode.BitsPerPel;
                    dm.dmFields |= DM_BITSPERPEL;
                }
                if (mode.DisplayOrientation != (int)dm.dmDisplayOrientation)
                {
                    dm.dmDisplayOrientation = (uint)mode.DisplayOrientation;
                    dm.dmFields |= DM_DISPLAYORIENTATION;
                }
                if (mode.DisplayFixedOutput != (int)dm.dmDisplayFixedOutput)
                {
                    dm.dmDisplayFixedOutput = (uint)mode.DisplayFixedOutput;
                    dm.dmFields |= DM_DISPLAYFIXEDOUTPUT;
                }

                // Never pass CDS_UPDATEREGISTRY so per-game overrides stay transient.
                uint flags = transientFullscreen ? CDS_FULLSCREEN : 0u;
                int rc = ChangeDisplaySettingsExW(deviceName, ref dm, IntPtr.Zero, flags, IntPtr.Zero);
                return rc == DISP_CHANGE_SUCCESSFUL;
            }
            catch
            {
                return false;
            }
        }

        public bool TryQueryHdr(string deviceName, out bool supported, out bool enabled)
        {
            supported = false;
            enabled = false;
            LUID adapterId;
            uint targetId;
            if (!TryFindTargetForDevice(deviceName, out adapterId, out targetId))
            {
                return false;
            }

            try
            {
                DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 info2 = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2();
                info2.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2;
                info2.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2));
                info2.header.adapterId = adapterId;
                info2.header.id = targetId;
                if (DisplayConfigGetDeviceInfo(ref info2) == ERROR_SUCCESS)
                {
                    bool limitedByPolicy = (info2.value & 0x8u) != 0u;
                    bool hdrSupported = (info2.value & 0x10u) != 0u;
                    bool hdrUserEnabled = (info2.value & 0x20u) != 0u;
                    supported = hdrSupported && !limitedByPolicy;
                    enabled = hdrUserEnabled;
                    return true;
                }

                DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO info = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
                info.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
                info.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO));
                info.header.adapterId = adapterId;
                info.header.id = targetId;
                if (DisplayConfigGetDeviceInfo(ref info) == ERROR_SUCCESS)
                {
                    bool acSupported = (info.value & 0x1u) != 0u;
                    bool acEnabled = (info.value & 0x2u) != 0u;
                    bool wideColorEnforced = (info.value & 0x4u) != 0u;
                    bool forceDisabled = (info.value & 0x8u) != 0u;
                    supported = acSupported && !forceDisabled && !wideColorEnforced;
                    enabled = acEnabled && !wideColorEnforced;
                    return true;
                }
            }
            catch
            {
            }
            return false;
        }

        public bool TrySetHdr(string deviceName, bool enabled)
        {
            LUID adapterId;
            uint targetId;
            if (!TryFindTargetForDevice(deviceName, out adapterId, out targetId))
            {
                return false;
            }

            try
            {
                DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 info2 = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2();
                info2.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO_2;
                info2.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2));
                info2.header.adapterId = adapterId;
                info2.header.id = targetId;
                if (DisplayConfigGetDeviceInfo(ref info2) == ERROR_SUCCESS)
                {
                    bool limitedByPolicy = (info2.value & 0x8u) != 0u;
                    bool hdrSupported = (info2.value & 0x10u) != 0u;
                    if (!hdrSupported || limitedByPolicy) return false;

                    DISPLAYCONFIG_SET_HDR_STATE setHdr = new DISPLAYCONFIG_SET_HDR_STATE();
                    setHdr.header.type = DISPLAYCONFIG_DEVICE_INFO_SET_HDR_STATE;
                    setHdr.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SET_HDR_STATE));
                    setHdr.header.adapterId = adapterId;
                    setHdr.header.id = targetId;
                    setHdr.value = enabled ? 1u : 0u;
                    return DisplayConfigSetDeviceInfo(ref setHdr) == ERROR_SUCCESS;
                }

                DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO info = new DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO();
                info.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO;
                info.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO));
                info.header.adapterId = adapterId;
                info.header.id = targetId;
                if (DisplayConfigGetDeviceInfo(ref info) != ERROR_SUCCESS)
                {
                    return false;
                }
                bool acSupported = (info.value & 0x1u) != 0u;
                bool wideColorEnforced = (info.value & 0x4u) != 0u;
                bool forceDisabled = (info.value & 0x8u) != 0u;
                if (!acSupported || forceDisabled || wideColorEnforced) return false;

                DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE setAc = new DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE();
                setAc.header.type = DISPLAYCONFIG_DEVICE_INFO_SET_ADVANCED_COLOR_STATE;
                setAc.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE));
                setAc.header.adapterId = adapterId;
                setAc.header.id = targetId;
                setAc.value = enabled ? 1u : 0u;
                return DisplayConfigSetDeviceInfo(ref setAc) == ERROR_SUCCESS;
            }
            catch
            {
                return false;
            }
        }

        public bool IsDeviceAttached(string deviceName)
        {
            if (string.IsNullOrEmpty(deviceName)) return false;
            string[] active = GetActiveDisplayDevices();
            foreach (string item in active)
            {
                if (string.Equals(item, deviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            GameDisplayMode dummy;
            return TryReadCurrentMode(deviceName, out dummy);
        }

        public string[] GetActiveDisplayDevices()
        {
            List<string> devices = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                DISPLAYCONFIG_PATH_INFO[] paths;
                if (TryQueryActivePaths(out paths))
                {
                    foreach (DISPLAYCONFIG_PATH_INFO path in paths)
                    {
                        if ((path.flags & DISPLAYCONFIG_PATH_ACTIVE) == 0u) continue;
                        string gdiName;
                        if (TryReadSourceDeviceName(path.sourceInfo.adapterId, path.sourceInfo.id, out gdiName)
                            && seen.Add(gdiName))
                        {
                            devices.Add(gdiName);
                        }
                    }
                }
            }
            catch
            {
            }

            if (devices.Count == 0)
            {
                try
                {
                    for (uint i = 0; i < 32; i++)
                    {
                        DISPLAY_DEVICEW dd = new DISPLAY_DEVICEW();
                        dd.cb = (uint)Marshal.SizeOf(typeof(DISPLAY_DEVICEW));
                        if (!EnumDisplayDevicesW(null, i, ref dd, 0u)) break;
                        if ((dd.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0u) continue;
                        string name = CleanString(dd.DeviceName);
                        if (!string.IsNullOrEmpty(name) && seen.Add(name))
                        {
                            devices.Add(name);
                        }
                    }
                }
                catch
                {
                }
            }

            return devices.ToArray();
        }

        private static bool TryFindTargetForDevice(string deviceName, out LUID adapterId, out uint targetId)
        {
            adapterId = default(LUID);
            targetId = 0u;
            if (string.IsNullOrEmpty(deviceName)) return false;

            DISPLAYCONFIG_PATH_INFO[] paths;
            if (!TryQueryActivePaths(out paths)) return false;

            foreach (DISPLAYCONFIG_PATH_INFO path in paths)
            {
                if ((path.flags & DISPLAYCONFIG_PATH_ACTIVE) == 0u) continue;
                string gdiName;
                if (TryReadSourceDeviceName(path.sourceInfo.adapterId, path.sourceInfo.id, out gdiName)
                    && string.Equals(gdiName, deviceName, StringComparison.OrdinalIgnoreCase))
                {
                    adapterId = path.targetInfo.adapterId;
                    targetId = path.targetInfo.id;
                    return true;
                }
            }
            return false;
        }

        private static bool TryQueryActivePaths(out DISPLAYCONFIG_PATH_INFO[] paths)
        {
            paths = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                uint numPaths, numModes;
                if (GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, out numPaths, out numModes) != ERROR_SUCCESS)
                {
                    return false;
                }
                if (numPaths == 0u)
                {
                    paths = new DISPLAYCONFIG_PATH_INFO[0];
                    return true;
                }
                DISPLAYCONFIG_PATH_INFO[] pathArr = new DISPLAYCONFIG_PATH_INFO[numPaths];
                DISPLAYCONFIG_MODE_INFO[] modeArr = new DISPLAYCONFIG_MODE_INFO[numModes > 0u ? numModes : 1u];
                int rc = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, ref numPaths, pathArr, ref numModes, modeArr, IntPtr.Zero);
                if (rc == ERROR_SUCCESS)
                {
                    if (numPaths < pathArr.Length)
                    {
                        DISPLAYCONFIG_PATH_INFO[] trimmed = new DISPLAYCONFIG_PATH_INFO[numPaths];
                        Array.Copy(pathArr, trimmed, (int)numPaths);
                        paths = trimmed;
                    }
                    else
                    {
                        paths = pathArr;
                    }
                    return true;
                }
                if (rc != ERROR_INSUFFICIENT_BUFFER)
                {
                    return false;
                }
            }
            return false;
        }

        private static bool TryReadSourceDeviceName(LUID adapterId, uint sourceId, out string deviceName)
        {
            deviceName = null;
            DISPLAYCONFIG_SOURCE_DEVICE_NAME src = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
            src.header.type = DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME;
            src.header.size = (uint)Marshal.SizeOf(typeof(DISPLAYCONFIG_SOURCE_DEVICE_NAME));
            src.header.adapterId = adapterId;
            src.header.id = sourceId;
            if (DisplayConfigGetDeviceInfo(ref src) != ERROR_SUCCESS)
            {
                return false;
            }
            deviceName = CleanString(src.viewGdiDeviceName);
            return !string.IsNullOrEmpty(deviceName);
        }

        private static DEVMODEW NewDevMode()
        {
            DEVMODEW dm = new DEVMODEW();
            dm.dmSize = (ushort)Marshal.SizeOf(typeof(DEVMODEW));
            return dm;
        }

        private static GameDisplayMode FromDevMode(DEVMODEW dm)
        {
            return new GameDisplayMode
            {
                Width = (int)dm.dmPelsWidth,
                Height = (int)dm.dmPelsHeight,
                RefreshHz = (int)dm.dmDisplayFrequency,
                BitsPerPel = (int)dm.dmBitsPerPel,
                DisplayOrientation = (int)dm.dmDisplayOrientation,
                DisplayFixedOutput = (int)dm.dmDisplayFixedOutput,
                DisplayFlags = (int)dm.dmDisplayFlags
            };
        }

        private static string CleanString(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            int idx = raw.IndexOf('\0');
            if (idx >= 0) raw = raw.Substring(0, idx);
            return raw.Trim();
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFOEXW lpmi);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplaySettingsExW(string lpszDeviceName, int iModeNum, ref DEVMODEW lpDevMode, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int ChangeDisplaySettingsExW(string lpszDeviceName, ref DEVMODEW lpDevMode, IntPtr hwnd, uint dwflags, IntPtr lParam);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayDevicesW(string lpDevice, uint iDevNum, ref DISPLAY_DEVICEW lpDisplayDevice, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

        [DllImport("user32.dll")]
        private static extern int QueryDisplayConfig(
            uint flags,
            ref uint numPathArrayElements,
            [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
            ref uint numModeInfoArrayElements,
            [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
            IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2 requestPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE setPacket);

        [DllImport("user32.dll")]
        private static extern int DisplayConfigSetDeviceInfo(ref DISPLAYCONFIG_SET_HDR_STATE setPacket);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int left;
            public int top;
            public int right;
            public int bottom;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MONITORINFOEXW
        {
            public uint cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string szDevice;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAY_DEVICEW
        {
            public uint cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceString;
            public uint StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string DeviceKey;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DEVMODEW
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmDeviceName;
            public ushort dmSpecVersion;
            public ushort dmDriverVersion;
            public ushort dmSize;
            public ushort dmDriverExtra;
            public uint dmFields;
            public int dmPositionX;
            public int dmPositionY;
            public uint dmDisplayOrientation;
            public uint dmDisplayFixedOutput;
            public short dmColor;
            public short dmDuplex;
            public short dmYResolution;
            public short dmTTOption;
            public short dmCollate;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string dmFormName;
            public ushort dmLogPixels;
            public uint dmBitsPerPel;
            public uint dmPelsWidth;
            public uint dmPelsHeight;
            public uint dmDisplayFlags;
            public uint dmDisplayFrequency;
            public uint dmICMMethod;
            public uint dmICMIntent;
            public uint dmMediaType;
            public uint dmDitherType;
            public uint dmReserved1;
            public uint dmReserved2;
            public uint dmPanningWidth;
            public uint dmPanningHeight;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct LUID
        {
            public uint LowPart;
            public int HighPart;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_RATIONAL
        {
            public uint Numerator;
            public uint Denominator;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_SOURCE_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_TARGET_INFO
        {
            public LUID adapterId;
            public uint id;
            public uint modeInfoIdx;
            public uint outputTechnology;
            public uint rotation;
            public uint scaling;
            public DISPLAYCONFIG_RATIONAL refreshRate;
            public uint scanLineOrdering;
            [MarshalAs(UnmanagedType.Bool)]
            public bool targetAvailable;
            public uint statusFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_PATH_INFO
        {
            public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
            public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
            public uint flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_MODE_INFO
        {
            public uint infoType;
            public uint id;
            public LUID adapterId;
            public ulong u0;
            public ulong u1;
            public ulong u2;
            public ulong u3;
            public ulong u4;
            public ulong u5;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
        {
            public uint type;
            public uint size;
            public LUID adapterId;
            public uint id;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string viewGdiDeviceName;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint value;
            public int colorEncoding;
            public uint bitsPerColorChannel;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint value;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO_2
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint value;
            public int colorEncoding;
            public uint bitsPerColorChannel;
            public uint activeColorMode;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DISPLAYCONFIG_SET_HDR_STATE
        {
            public DISPLAYCONFIG_DEVICE_INFO_HEADER header;
            public uint value;
        }
    }
}
