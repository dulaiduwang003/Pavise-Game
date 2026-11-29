using System;
using System.Collections.Generic;
using System.Globalization;

namespace PaviseApp
{
    internal static class LogEventProjection
    {
        private sealed class Boundary
        {
            internal string Token;

            internal string State;

            internal string Name;
        }

        internal static void AssignSessions(IList<LogEventEntry> chronological)
        {
            if (chronological == null)
            {
                return;
            }
            Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, string> dictionary2 = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, int> counts = new Dictionary<string, int>(StringComparer.Ordinal);
            string message = "";
            string message2 = "";
            string message3 = "";
            int assignSessionsValue = -1;
            bool endedWithoutStart = false;
            for (int i = 0; i < chronological.Count; i++)
            {
                LogEventEntry logEventEntry = chronological[i];
                if (logEventEntry == null)
                {
                    continue;
                }
                logEventEntry.SessionToken = (logEventEntry.SessionName = (logEventEntry.Phase = ""));
                string bodyResult = Body(logEventEntry.Raw);
                Boundary boundary = SessionBoundary(bodyResult);
                string token;
                string action;
                string state;
                bool autoSucceeded = Auto(bodyResult, out token, out action, out state);
                string remaining;
                bool stripPrefixSucceeded = StripPrefix(bodyResult, new string[2] { "游戏模式激活 检测到 ", "Game mode activated, detected " }, out remaining);
                string remaining2;
                bool stripPrefixSucceeded2 = StripPrefix(bodyResult, new string[2] { "游戏模式 检测目标变更 ", "Game mode detection target changed " }, out remaining2);
                if (boundary != null)
                {
                    if (boundary.State == "start")
                    {
                        string message4 = message;
                        if (message4.StartsWith("legacy:", StringComparison.Ordinal) && assignSessionsValue < 0 && Phase(dictionary2, message4) == "active" && (boundary.Name.Length == 0 || Name(dictionary, message4) == boundary.Name))
                        {
                            Remap(chronological, i, message4, boundary.Token);
                        }
                        message = boundary.Token;
                        message2 = "";
                        if (!string.IsNullOrEmpty(boundary.Name))
                        {
                            dictionary[message] = boundary.Name;
                        }
                        else if (!string.IsNullOrEmpty(message3))
                        {
                            dictionary[message] = message3;
                        }
                        else if (dictionary.ContainsKey(message4))
                        {
                            dictionary[message] = dictionary[message4];
                        }
                        dictionary2[message] = "active";
                        AttachPendingChange(chronological, assignSessionsValue, message, Name(dictionary, message));
                        message3 = "";
                        assignSessionsValue = -1;
                        endedWithoutStart = false;
                    }
                    else
                    {
                        if (!string.IsNullOrEmpty(boundary.Name))
                        {
                            dictionary[boundary.Token] = boundary.Name;
                        }
                        dictionary2[boundary.Token] = ((boundary.State == "end") ? "restore" : boundary.State);
                    }
                    logEventEntry.SessionToken = boundary.Token;
                    logEventEntry.SessionName = Name(dictionary, boundary.Token);
                    logEventEntry.Phase = boundary.State;
                    if (boundary.State == "restored" || boundary.State == "restore-failed")
                    {
                        if (message == boundary.Token)
                        {
                            message = "";
                        }
                        message2 = ((boundary.State == "restore-failed") ? boundary.Token : "");
                    }
                    else if (boundary.State == "end" && message.Length == 0)
                    {
                        message = boundary.Token;
                    }
                    continue;
                }
                if (stripPrefixSucceeded2)
                {
                    message3 = remaining2;
                    assignSessionsValue = i;
                    endedWithoutStart = false;
                }
                else if (stripPrefixSucceeded)
                {
                    message = SyntheticToken(logEventEntry, remaining, counts);
                    dictionary[message] = remaining;
                    dictionary2[message] = "active";
                    message2 = "";
                }
                if (autoSucceeded)
                {
                    bool isSessionAction = IsSessionAction(action);
                    if (isSessionAction && IsStarted(state))
                    {
                        string message5 = message;
                        if (message5.StartsWith("legacy:", StringComparison.Ordinal) && assignSessionsValue < 0 && Phase(dictionary2, message5) == "active")
                        {
                            Remap(chronological, i, message5, token);
                        }
                        message = token;
                        if (!dictionary.ContainsKey(message))
                        {
                            dictionary[message] = ((message3.Length > 0) ? message3 : Name(dictionary, message5));
                        }
                        dictionary2[message] = "active";
                        message2 = "";
                        AttachPendingChange(chronological, assignSessionsValue, message, Name(dictionary, message));
                        message3 = "";
                        assignSessionsValue = -1;
                        endedWithoutStart = false;
                    }
                    else if (token.Length > 0 && message.Length == 0 && !dictionary2.ContainsKey(token))
                    {
                        message = token;
                        dictionary2[message] = "fragment";
                    }
                    logEventEntry.SessionToken = token;
                    logEventEntry.SessionName = Name(dictionary, token);
                    logEventEntry.Phase = Phase(dictionary2, token);
                    if (isSessionAction && (IsRestored(state) || IsRestoreFailed(state)))
                    {
                        logEventEntry.Phase = (IsRestored(state) ? "restored" : "restore-failed");
                        dictionary2[token] = logEventEntry.Phase;
                        if (message == token)
                        {
                            message = "";
                        }
                        message2 = (IsRestoreFailed(state) ? token : "");
                    }
                    else if (isSessionAction && IsStarted(state))
                    {
                        logEventEntry.Phase = "start";
                    }
                    continue;
                }
                if (endedWithoutStart && !stripPrefixSucceeded2 && !ReliableStartAhead(chronological, i))
                {
                    message = SyntheticToken(chronological[assignSessionsValue], message3, counts);
                    dictionary[message] = message3;
                    dictionary2[message] = "active";
                    AttachPendingChange(chronological, assignSessionsValue, message, message3);
                    message3 = "";
                    assignSessionsValue = -1;
                    endedWithoutStart = false;
                }
                string sessionTokenValue = message;
                if (sessionTokenValue.Length == 0 && message2.Length > 0 && RestorationText(bodyResult))
                {
                    sessionTokenValue = message2;
                }
                logEventEntry.SessionToken = sessionTokenValue;
                logEventEntry.SessionName = Name(dictionary, sessionTokenValue);
                logEventEntry.Phase = Phase(dictionary2, sessionTokenValue);
                if (stripPrefixSucceeded)
                {
                    logEventEntry.Phase = "start";
                }
                if (bodyResult.StartsWith("本局结束 ", StringComparison.Ordinal) || bodyResult.StartsWith("Match ended ", StringComparison.Ordinal))
                {
                    if (sessionTokenValue.Length > 0)
                    {
                        dictionary2[sessionTokenValue] = "restore";
                    }
                    logEventEntry.Phase = "end";
                    if (assignSessionsValue >= 0)
                    {
                        endedWithoutStart = true;
                    }
                }
                else if (bodyResult.StartsWith("游戏模式解除 ", StringComparison.Ordinal) || bodyResult.StartsWith("Game mode ended ", StringComparison.Ordinal))
                {
                    logEventEntry.Phase = "restore";
                    if (sessionTokenValue.StartsWith("legacy:", StringComparison.Ordinal))
                    {
                        message = "";
                        message2 = sessionTokenValue;
                    }
                }
            }
            for (int j = 0; j < chronological.Count; j++)
            {
                if (chronological[j] != null && chronological[j].SessionToken.Length > 0)
                {
                    chronological[j].SessionName = Name(dictionary, chronological[j].SessionToken);
                }
            }
        }

        internal static string SelectSession(IList<LogEventEntry> events, string active)
        {
            if (!string.IsNullOrEmpty(active))
            {
                return active;
            }
            string selectSessionResult = "";
            string result = "";
            HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < events.Count; i++)
            {
                LogEventEntry logEventEntry = events[i];
                if (logEventEntry != null && logEventEntry.SessionToken.Length != 0)
                {
                    result = logEventEntry.SessionToken;
                    if (logEventEntry.Phase == "start" || (logEventEntry.Phase == "fragment" && hashSet.Add(logEventEntry.SessionToken)))
                    {
                        selectSessionResult = logEventEntry.SessionToken;
                    }
                }
            }
            if (selectSessionResult.Length <= 0)
            {
                return result;
            }
            return selectSessionResult;
        }

        private static string Stamp(LogEventEntry e)
        {
            if (e.Timestamp == DateTime.MinValue)
            {
                return e.Date + " " + e.Time;
            }
            return e.Timestamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        private static string Body(string raw)
        {
            string trimmed = (raw ?? "").Trim();
            DateTime result;
            if (trimmed.Length >= 19 && DateTime.TryParseExact(trimmed.Substring(0, 19), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
            {
                trimmed = trimmed.Substring(19).Trim();
            }
            trimmed = LogText.Canonical(trimmed);
            string[] textEntries = new string[4] { "WARN ", "FAIL ", "INFO ", "PASS " };
            for (int i = 0; i < textEntries.Length; i++)
            {
                if (trimmed.StartsWith(textEntries[i], StringComparison.Ordinal))
                {
                    return trimmed.Substring(textEntries[i].Length).Trim();
                }
            }
            return trimmed;
        }

        private static Boundary SessionBoundary(string body)
        {
            if (!body.StartsWith("SESSION [", StringComparison.Ordinal))
            {
                return null;
            }
            int matchIndex = body.IndexOf(']', 9);
            if (matchIndex <= 9)
            {
                return null;
            }
            int matchIndex2 = body.IndexOf('|', matchIndex + 1);
            string stateValue = ((matchIndex2 < 0) ? body.Substring(matchIndex + 1) : body.Substring(matchIndex + 1, matchIndex2 - matchIndex - 1)).Trim();
            if (stateValue != "start" && stateValue != "end" && stateValue != "restored" && stateValue != "restore-failed")
            {
                return null;
            }
            Boundary boundary = new Boundary();
            boundary.Token = body.Substring(9, matchIndex - 9);
            boundary.State = stateValue;
            boundary.Name = ((matchIndex2 < 0) ? "" : body.Substring(matchIndex2 + 1).Trim());
            return boundary;
        }

        private static bool Auto(string body, out string token, out string action, out string state)
        {
            token = (action = (state = ""));
            if (!body.StartsWith("AUTO [", StringComparison.Ordinal))
            {
                return false;
            }
            int matchIndex = body.IndexOf(']', 6);
            int matchIndex2 = ((matchIndex >= 0) ? body.IndexOf('|', matchIndex + 1) : (-1));
            if (matchIndex < 6)
            {
                return false;
            }
            token = body.Substring(6, matchIndex - 6);
            if (matchIndex2 <= matchIndex + 1)
            {
                return true;
            }
            action = body.Substring(matchIndex + 1, matchIndex2 - matchIndex - 1).Trim();
            state = body.Substring(matchIndex2 + 1).Trim();
            return true;
        }

        private static bool IsSessionAction(string action)
        {
            switch (action)
            {
            default:
                return action == Lang.T("auto.log.session");
            case "session":
            case "本次对局":
            case "Game session":
                return true;
            }
        }

        private static bool IsStarted(string state)
        {
            switch (state)
            {
            default:
                return state == Lang.T("auto.log.started");
            case "started":
            case "已开始接管":
            case "Session management started":
                return true;
            }
        }

        private static bool IsRestored(string state)
        {
            switch (state)
            {
            default:
                return state == Lang.T("auto.log.restored");
            case "restored":
            case "已还原":
            case "Restored":
                return true;
            }
        }

        private static bool IsRestoreFailed(string state)
        {
            switch (state)
            {
            default:
                return state == Lang.T("auto.log.restore-failed");
            case "restore-failed":
            case "还原失败":
            case "Could not restore":
                return true;
            }
        }

        private static bool StripPrefix(string body, string[] prefixes, out string remaining)
        {
            for (int i = 0; i < prefixes.Length; i++)
            {
                if (body.StartsWith(prefixes[i], StringComparison.Ordinal))
                {
                    remaining = body.Substring(prefixes[i].Length).Trim();
                    return true;
                }
            }
            remaining = "";
            return false;
        }

        private static string SyntheticToken(LogEventEntry e, string name, Dictionary<string, int> counts)
        {
            string nameOffset = Stamp(e) + "\u001f" + name;
            int value;
            counts.TryGetValue(nameOffset, out value);
            counts[nameOffset] = value + 1;
            return "legacy:" + nameOffset + "\u001f" + value.ToString(CultureInfo.InvariantCulture);
        }

        private static void Remap(IList<LogEventEntry> events, int end, string old, string replacement)
        {
            for (int eventsIndex = end - 1; eventsIndex >= 0; eventsIndex--)
            {
                if (events[eventsIndex] != null && events[eventsIndex].SessionToken == old)
                {
                    events[eventsIndex].SessionToken = replacement;
                }
            }
        }

        private static void AttachPendingChange(IList<LogEventEntry> events, int index, string token, string name)
        {
            if (index >= 0 && index < events.Count && events[index] != null)
            {
                events[index].SessionToken = token;
                events[index].SessionName = name;
                events[index].Phase = "start";
            }
        }

        private static bool ReliableStartAhead(IList<LogEventEntry> events, int from)
        {
            for (int i = from; i < events.Count; i++)
            {
                if (events[i] != null)
                {
                    string bodyResult = Body(events[i].Raw);
                    Boundary boundary = SessionBoundary(bodyResult);
                    if (boundary != null && boundary.State == "start")
                    {
                        return true;
                    }
                    string token;
                    string action;
                    string state;
                    if (Auto(bodyResult, out token, out action, out state) && IsSessionAction(action) && IsStarted(state))
                    {
                        return true;
                    }
                    if (bodyResult.StartsWith("游戏模式激活 检测到 ", StringComparison.Ordinal) || bodyResult.StartsWith("Game mode activated, detected ", StringComparison.Ordinal) || bodyResult.StartsWith("游戏模式 检测目标变更 ", StringComparison.Ordinal) || bodyResult.StartsWith("Game mode detection target changed ", StringComparison.Ordinal) || bodyResult.StartsWith("游戏模式解除 ", StringComparison.Ordinal) || bodyResult.StartsWith("Game mode ended ", StringComparison.Ordinal))
                    {
                        return false;
                    }
                }
            }
            return false;
        }

        private static string Name(Dictionary<string, string> names, string token)
        {
            string value;
            if (!names.TryGetValue(token, out value))
            {
                return "";
            }
            return value;
        }

        private static string Phase(Dictionary<string, string> phases, string token)
        {
            string value;
            if (!phases.TryGetValue(token, out value))
            {
                return "";
            }
            return value;
        }

        private static bool RestorationText(string body)
        {
            if (body.IndexOf("还原", StringComparison.Ordinal) < 0 && body.IndexOf("恢复", StringComparison.Ordinal) < 0)
            {
                return body.IndexOf("restore", StringComparison.OrdinalIgnoreCase) >= 0
                    || body.StartsWith("Focus Job recovery incomplete:", StringComparison.OrdinalIgnoreCase)
                    || body.IndexOf(" recovery record could not be written; no start was issued", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return true;
        }
    }
}
