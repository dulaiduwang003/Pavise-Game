using System;

namespace PaviseApp
{
    internal static class GameInputRestoreChecks
    {
        private static readonly GameInputProcess Game = new GameInputProcess(17, 110);
        private static readonly GameInputWindow GameWindow = new GameInputWindow(new IntPtr(1), new IntPtr(2), 100, Game.Pid);
        private static readonly GameInputWindow DesktopWindow = new GameInputWindow(new IntPtr(3), new IntPtr(4), 200, 28);
        private static readonly IntPtr Pinyin = new IntPtr(0x08040804);
        private static readonly IntPtr OtherLayout = new IntPtr(0x04110411);
        private static readonly IntPtr Us = GameInputLanguage.UsEnglishLayout;

        private sealed class Lease : IGameInputProcessLease
        {
            public long Creation { get; set; }
            public bool IsAlive { get { return true; } }
            public void Dispose() { }
        }

        private sealed class LayoutApi : IGameInputLanguageApi
        {
            internal bool? Shared = true;
            internal bool GameAlive = true;
            internal bool CanReadProfile = true;
            internal long Now;
            internal IntPtr GameLayout = Pinyin;
            internal IntPtr DesktopLayout = Pinyin;
            internal GameInputWindow Foreground = GameWindow;
            internal int Requests;
            internal int ProfileRestores;
            internal GameInputWindow LastTarget;
            internal Action AfterRequest;
            internal bool DelayedApply;
            internal GameInputSendResult Reply = GameInputSendResult.Processed;
            internal int ReplyError;

            public int CurrentProcessId { get { return 1; } }
            public bool TryGetForeground(out GameInputWindow window) { window = Foreground; return window != null; }
            public bool IsWindowThread(GameInputWindow window) { return window.Pid != Game.Pid || GameAlive; }
            public bool? IsLayoutShared() { return Shared; }
            public IntPtr[] GetKeyboardLayouts() { return new[] { Pinyin, OtherLayout, Us }; }
            public IntPtr GetKeyboardLayout(uint thread) { return Shared != false || thread == GameWindow.ThreadId ? GameLayout : DesktopLayout; }

            public IGameInputProcessLease OpenProcess(int pid, out bool knownGone)
            {
                knownGone = pid == Game.Pid && !GameAlive;
                return knownGone ? null : new Lease { Creation = pid == Game.Pid ? Game.Creation : 210 };
            }

            public Func<EnglishInputRestoreResult> CaptureSharedRestore(IntPtr layout)
            {
                if (!CanReadProfile) return null;
                return delegate
                {
                    if (GameLayout != Us) return EnglishInputRestoreResult.Skipped;
                    ProfileRestores++;
                    GameLayout = layout;
                    return EnglishInputRestoreResult.Restored;
                };
            }

            public GameInputSendResult SendRequest(GameInputWindow window, IntPtr layout, uint timeout, Func<bool> mayContinue, out int error)
            {
                error = 0;
                if (!mayContinue()) return GameInputSendResult.NotIssued;
                Requests++;
                LastTarget = window;
                if (Reply != GameInputSendResult.Processed) { error = ReplyError; return Reply; }
                if (DelayedApply) return GameInputSendResult.Processed;
                if (Shared != false || window.ThreadId == GameWindow.ThreadId) GameLayout = layout;
                else DesktopLayout = layout;
                if (AfterRequest != null) AfterRequest();
                return GameInputSendResult.Processed;
            }
        }

        private static void Check(bool condition, string explanation)
        {
            if (!condition) throw new InvalidOperationException(explanation);
        }

        private static EnglishInputOnce Begin(LayoutApi api)
        {
            var once = new EnglishInputOnce(new GameInputLanguage(api), () => api.Now);
            once.Begin("game", Game, true, () => true);
            return once;
        }

        private static void SwitchToUs(EnglishInputOnce once, LayoutApi api)
        {
            var outcome = once.Step("game", Game, () => true);
            Check(outcome != null && outcome.Result == EnglishInputResult.Changed && api.GameLayout == Us, "Entry did not apply the US layout.");
        }

        private static void RestoreSharedAfterGameCloses(bool exactProfile)
        {
            var api = new LayoutApi { CanReadProfile = exactProfile };
            var once = Begin(api);
            SwitchToUs(once, api);
            api.GameAlive = false;
            api.Foreground = exactProfile ? null : DesktopWindow;
            once.End();
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.Restored && api.GameLayout == Pinyin, "Exit failed to restore the previous shared input method.");
            Check(exactProfile ? api.ProfileRestores == 1 && api.Requests == 1 : api.LastTarget == DesktopWindow && api.Requests == 2,
                "The restore used the wrong scope or window after the game closed.");
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.None, "A completed restore repeated.");
        }

        private static void PreserveManualChoiceAndAlreadyUs()
        {
            var api = new LayoutApi();
            var once = Begin(api);
            SwitchToUs(once, api);
            api.GameLayout = OtherLayout;
            once.End();
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.Skipped && api.GameLayout == OtherLayout, "Exit overrode the user's newer layout.");

            api = new LayoutApi { GameLayout = Us };
            once = Begin(api);
            Check(once.Step("game", Game, () => true).Result == EnglishInputResult.AlreadyEnglish, "The existing US layout prompted an entry change.");
            once.End();
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.None && api.Requests == 0, "Exit restored a layout that Pavise never changed.");
        }

        private static void RestoreLocalWindow(bool closes)
        {
            var api = new LayoutApi { Shared = false, DesktopLayout = OtherLayout };
            var once = Begin(api);
            SwitchToUs(once, api);
            api.GameAlive = !closes;
            api.Foreground = DesktopWindow;
            once.End();
            Check(once.RestoreEnded(true) == (closes ? EnglishInputRestoreResult.Skipped : EnglishInputRestoreResult.Restored)
                && api.DesktopLayout == OtherLayout && api.LastTarget.Pid == Game.Pid && (closes || api.GameLayout == Pinyin),
                "Per-window restoration used the new foreground window or lost the original game layout.");
        }

        private static void RestoreAfterInFlightChangeAndStopRetrying()
        {
            var api = new LayoutApi { CanReadProfile = false };
            var once = Begin(api);
            api.AfterRequest = delegate
            {
                once.End();
                Check(once.RestoreEnded(true) == EnglishInputRestoreResult.Pending, "Restore raced a change still in progress.");
            };
            SwitchToUs(once, api);
            api.AfterRequest = null;
            api.Foreground = null;
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.Pending, "Restore lost the receipt before the foreground window was ready.");
            api.Foreground = DesktopWindow;
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.Restored && api.GameLayout == Pinyin, "Restore lost the change completed during exit.");

            api = new LayoutApi { CanReadProfile = false };
            once = Begin(api);
            SwitchToUs(once, api);
            once.End();
            api.Foreground = null;
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.Pending, "A transient lack of focus did not defer restoration.");
            api.Now = 4000;
            api.Foreground = DesktopWindow;
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.Failed && api.Requests == 1, "Expired restoration changed a later window.");
        }

        private static void RestoreAfterLateChange()
        {
            var api = new LayoutApi { DelayedApply = true };
            var once = Begin(api);
            var outcome = once.Step("game", Game, () => true);
            Check(outcome != null && outcome.Result == EnglishInputResult.Unconfirmed, "A request without a visible change was not unconfirmed.");
            api.GameLayout = Us;
            api.DelayedApply = false;
            once.End();
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.Restored && api.GameLayout == Pinyin, "A change that landed late was never restored.");

            api = new LayoutApi { DelayedApply = true };
            once = Begin(api);
            once.Step("game", Game, () => true);
            once.End();
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.Skipped && api.GameLayout == Pinyin && api.Requests == 1, "A request that never landed was undone.");

            api = new LayoutApi { Reply = GameInputSendResult.Failed, ReplyError = 5 };
            once = Begin(api);
            Check(once.Step("game", Game, () => true).Result == EnglishInputResult.Denied, "A refused request was not reported as denied.");
            once.End();
            Check(once.RestoreEnded(true) == EnglishInputRestoreResult.None, "A refused request scheduled a restore.");
        }

        internal static void Run()
        {
            RestoreSharedAfterGameCloses(true);
            RestoreSharedAfterGameCloses(false);
            PreserveManualChoiceAndAlreadyUs();
            RestoreLocalWindow(true);
            RestoreLocalWindow(false);
            RestoreAfterInFlightChangeAndStopRetrying();
            RestoreAfterLateChange();
            Console.WriteLine("PASS game input restoration: shared profile and layout, per-window scope, manual choice, exit race, bounded retry");
        }
    }
}
