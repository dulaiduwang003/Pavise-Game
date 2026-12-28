using System;

namespace PaviseApp
{
    internal sealed class GameInputLanguage : IGameInputLanguage
    {
        internal const uint RequestTimeoutMs = 500u;

        // 英语（美国）/ 美式键盘的 HKL。启用 TSF 时，ImmIsIME 也可能对这个布局返回 true。
        internal static readonly IntPtr UsEnglishLayout = new IntPtr(0x04090409);

        private readonly IGameInputLanguageApi api;

        internal GameInputLanguage()
            : this(new WindowsGameInputLanguageApi())
        {
        }

        internal GameInputLanguage(IGameInputLanguageApi value)
        {
            if (value == null)
            {
                throw new ArgumentNullException("value");
            }
            api = value;
        }

        private static bool Allowed(Func<bool> check)
        {
            if (check != null)
            {
                return check();
            }
            return false;
        }

        private bool SameTarget(GameInputProcess process, IGameInputProcessLease lease, GameInputWindow window, Func<bool> mayContinue)
        {
            GameInputWindow window2;
            if (Allowed(mayContinue) && lease.Creation == process.Creation && lease.IsAlive && api.TryGetForeground(out window2) && window.SameAs(window2))
            {
                return window2.Pid == process.Pid;
            }
            return false;
        }

        public EnglishInputOutcome TryOnce(GameInputProcess process, Func<bool> claim, Func<bool> mayContinue)
        {
            bool attempted = false;
            try
            {
                if (!Allowed(mayContinue))
                {
                    return new EnglishInputOutcome(EnglishInputResult.Canceled);
                }
                if (!process.IsValid || process.Pid == api.CurrentProcessId)
                {
                    return new EnglishInputOutcome(EnglishInputResult.Unavailable);
                }
                GameInputWindow window;
                if (!api.TryGetForeground(out window) || window == null || window.Pid != process.Pid)
                {
                    return new EnglishInputOutcome(EnglishInputResult.WaitingForGameWindow);
                }
                bool knownGone;
                IGameInputProcessLease lease = api.OpenProcess(process.Pid, out knownGone);
                try
                {
                    if (lease == null)
                    {
                        return new EnglishInputOutcome(knownGone ? EnglishInputResult.TargetChanged : EnglishInputResult.Unavailable);
                    }
                    if (!SameTarget(process, lease, window, mayContinue))
                    {
                        return new EnglishInputOutcome(EnglishInputResult.TargetChanged);
                    }
                    if (!Allowed(claim))
                    {
                        return new EnglishInputOutcome(EnglishInputResult.Canceled);
                    }
                    IntPtr initial = api.GetKeyboardLayout(window.ThreadId);
                    if (initial == IntPtr.Zero)
                    {
                        return new EnglishInputOutcome(EnglishInputResult.Unavailable);
                    }
                    if (initial == UsEnglishLayout)
                    {
                        return new EnglishInputOutcome(EnglishInputResult.AlreadyEnglish);
                    }
                    IntPtr[] keyboardLayouts = api.GetKeyboardLayouts();
                    if (keyboardLayouts == null)
                    {
                        return new EnglishInputOutcome(EnglishInputResult.Unavailable);
                    }
                    if (Array.IndexOf(keyboardLayouts, UsEnglishLayout) < 0)
                    {
                        return new EnglishInputOutcome(EnglishInputResult.NoEnglishLayout);
                    }
                    if (!SameTarget(process, lease, window, mayContinue))
                    {
                        return new EnglishInputOutcome(EnglishInputResult.TargetChanged);
                    }
                    IntPtr keyboardLayout = api.GetKeyboardLayout(window.ThreadId);
                    if (keyboardLayout != initial)
                    {
                        return new EnglishInputOutcome(keyboardLayout == UsEnglishLayout ? EnglishInputResult.AlreadyEnglish : EnglishInputResult.TargetChanged);
                    }
                    bool shared = api.IsLayoutShared() == true;
                    Func<EnglishInputRestoreResult> sharedRestore = shared ? api.CaptureSharedRestore(initial) : null;
                    Func<bool> mayContinue2 = () => SameTarget(process, lease, window, mayContinue) && api.GetKeyboardLayout(window.ThreadId) == initial;
                    Func<EnglishInputRestoreResult> restore = () => RestoreLayout(process, window, initial, shared, sharedRestore);
                    attempted = true;
                    int error;
                    switch (api.SendRequest(window, UsEnglishLayout, RequestTimeoutMs, mayContinue2, out error))
                    {
                    case GameInputSendResult.NotIssued:
                        return new EnglishInputOutcome(EnglishInputResult.Canceled);
                    case GameInputSendResult.Failed:
                        return error == 5 ? new EnglishInputOutcome(EnglishInputResult.Denied, true, error)
                            : new EnglishInputOutcome(EnglishInputResult.Unavailable, true, error, restore);
                    default:
                        if (!SwitchConfirmed(lease, window, shared))
                        {
                            return new EnglishInputOutcome(EnglishInputResult.Unconfirmed, true, 0, restore);
                        }
                        return new EnglishInputOutcome(EnglishInputResult.Changed, true, 0, restore);
                    }
                }
                finally
                {
                    if (lease != null)
                    {
                        lease.Dispose();
                    }
                }
            }
            catch
            {
                return new EnglishInputOutcome(EnglishInputResult.Unavailable, attempted, 0);
            }
        }

        private static GameInputWindow TopLevel(GameInputWindow window)
        {
            return new GameInputWindow(window.Foreground, window.Foreground, window.ThreadId, window.Pid);
        }

        private bool SwitchConfirmed(IGameInputProcessLease lease, GameInputWindow window, bool shared)
        {
            if (lease.IsAlive && api.IsWindowThread(TopLevel(window)) && api.GetKeyboardLayout(window.ThreadId) == UsEnglishLayout)
                return true;

            GameInputWindow foreground;
            return shared && api.IsLayoutShared() == true && api.TryGetForeground(out foreground) && foreground != null
                && api.GetKeyboardLayout(foreground.ThreadId) == UsEnglishLayout;
        }

        private EnglishInputRestoreResult RestoreLayout(GameInputProcess game, GameInputWindow gameWindow, IntPtr original,
            bool wasShared, Func<EnglishInputRestoreResult> sharedRestore)
        {
            bool? currentScope = api.IsLayoutShared();
            if (!currentScope.HasValue) return EnglishInputRestoreResult.Pending;
            bool shared = currentScope.Value;
            if (shared && !wasShared) return EnglishInputRestoreResult.Skipped;
            if (shared && sharedRestore != null) return sharedRestore();

            GameInputWindow target = gameWindow;
            if (shared && (!api.TryGetForeground(out target) || target == null)) return EnglishInputRestoreResult.Pending;
            if (!shared && !api.IsWindowThread(target)) target = TopLevel(gameWindow);
            if (!api.IsWindowThread(target)) return shared ? EnglishInputRestoreResult.Pending : EnglishInputRestoreResult.Skipped;

            bool knownGone;
            using (IGameInputProcessLease lease = api.OpenProcess(target.Pid, out knownGone))
            {
                if (lease == null) return !knownGone || shared ? EnglishInputRestoreResult.Pending : EnglishInputRestoreResult.Skipped;
                if (!shared && (lease.Creation != game.Creation || !lease.IsAlive)) return EnglishInputRestoreResult.Skipped;

                IntPtr currentLayout = api.GetKeyboardLayout(target.ThreadId);
                if (currentLayout == IntPtr.Zero) return EnglishInputRestoreResult.Pending;
                if (currentLayout != UsEnglishLayout) return EnglishInputRestoreResult.Skipped;

                IntPtr[] layouts = api.GetKeyboardLayouts();
                if (layouts == null) return EnglishInputRestoreResult.Pending;
                if (Array.IndexOf(layouts, original) < 0) return EnglishInputRestoreResult.Failed;

                Func<bool> stillApplied = delegate
                {
                    if (api.IsLayoutShared() != shared || !lease.IsAlive || !api.IsWindowThread(target)) return false;
                    GameInputWindow foreground;
                    return (!shared || (api.TryGetForeground(out foreground) && target.SameAs(foreground)))
                        && api.GetKeyboardLayout(target.ThreadId) == UsEnglishLayout;
                };
                int error;
                if (api.SendRequest(target, original, RequestTimeoutMs, stillApplied, out error) == GameInputSendResult.Processed
                    && lease.IsAlive && api.IsWindowThread(target) && api.GetKeyboardLayout(target.ThreadId) == original)
                    return EnglishInputRestoreResult.Restored;
                return EnglishInputRestoreResult.Pending;
            }
        }

        public GameInputProcessState Probe(GameInputProcess process)
        {
            if (!process.IsValid)
            {
                return GameInputProcessState.Gone;
            }
            try
            {
                bool knownGone;
                using (IGameInputProcessLease gameInputProcessLease = api.OpenProcess(process.Pid, out knownGone))
                {
                    if (gameInputProcessLease == null)
                    {
                        return knownGone ? GameInputProcessState.Gone : GameInputProcessState.Unknown;
                    }
                    return (gameInputProcessLease.Creation != process.Creation || !gameInputProcessLease.IsAlive) ? GameInputProcessState.Gone : GameInputProcessState.Alive;
                }
            }
            catch
            {
                return GameInputProcessState.Unknown;
            }
        }
    }
}
