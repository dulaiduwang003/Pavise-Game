using System;

namespace PaviseApp
{
    internal sealed class LogEventEntry
    {
        public string Raw = "";

        public string Date = "-- --";

        public string Time = "--:--:--";

        public string Module = "SYSTEM";

        public string Message = "";

        public LogEventSeverity Severity;

        public DateTime Timestamp;

        public string SessionToken = "";

        public string SessionName = "";

        public string Phase = "";

        public string StableKey = "";
    }
}
