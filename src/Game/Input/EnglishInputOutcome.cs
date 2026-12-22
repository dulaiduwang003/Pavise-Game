using System;

namespace PaviseApp
{
    internal enum EnglishInputRestoreResult
    {
        None,
        Pending,
        Restored,
        Skipped,
        Failed
    }

    internal sealed class EnglishInputOutcome
    {
        internal readonly EnglishInputResult Result;

        internal readonly bool RequestAttempted;

        internal readonly int Error;

        internal readonly Func<EnglishInputRestoreResult> Restore;

        internal EnglishInputOutcome(EnglishInputResult result)
            : this(result, false, 0)
        {
        }

        internal EnglishInputOutcome(EnglishInputResult result, bool attempted, int error, Func<EnglishInputRestoreResult> restore = null)
        {
            Result = result;
            RequestAttempted = attempted;
            Error = error;
            Restore = restore;
        }
    }
}
