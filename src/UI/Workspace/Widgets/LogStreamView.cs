using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class LogStreamView : ScrollableControl
    {
        internal static void CountIssues(string raw, out int warnings, out int errors)
        {
            warnings = errors = 0;
            foreach (LogEventEntry entry in ParseEvents(raw))
            {
                if (entry.Severity == LogEventSeverity.Warning) warnings++;
                if (entry.Severity == LogEventSeverity.Error) errors++;
            }
        }

        private sealed class ViewAnchor
        {
            internal string Key;

            internal string Raw;

            internal string SelectedKey;

            internal string SelectedRaw;

            internal int Row;

            internal int Pixel;

            internal int Offset;
        }

        private readonly List<LogEventEntry> all = new List<LogEventEntry>();
        private readonly List<LogEventEntry> groups = new List<LogEventEntry>();

        private string source = "";

        private int filter;

        private bool hasDiagnosticSession;

        private bool issuesOnly;

        internal bool IssuesOnly
        {
            get { return issuesOnly; }
            set
            {
                if (issuesOnly == value) return;
                issuesOnly = value;
                RebuildShown(false);
            }
        }

        private string sessionToken = "";

        private int selected = -1;

        public string SessionToken
        {
            get
            {
                return sessionToken;
            }
            set
            {
                string valueOffset = value ?? "";
                if (sessionToken != valueOffset)
                {
                    sessionToken = valueOffset;
                    RebuildShown(false);
                }
            }
        }

        public int GroupCount
        {
            get
            {
                return groups.Count;
            }
        }

        public int GroupWarningCount { get; private set; }

        public int GroupErrorCount { get; private set; }

        public int GroupNormalCount
        {
            get
            {
                return GroupCount - GroupErrorCount - GroupWarningCount;
            }
        }

        public int TotalCount
        {
            get
            {
                return all.Count;
            }
        }

        public int WarningCount { get; private set; }

        public int ErrorCount { get; private set; }

        public string LatestTime
        {
            get
            {
                if (all.Count <= 0)
                {
                    return "--:--:--";
                }
                return all[0].Time;
            }
        }

        public string SelectedRaw
        {
            get
            {
                if (selected < 0 || selected >= groups.Count)
                {
                    return "";
                }
                return groups[selected].Raw;
            }
        }

        private int RowH
        {
            get
            {
                return Theme.S(68);
            }
        }

        public int Filter
        {
            get
            {
                return filter;
            }
            set
            {
                int valueSnapshot = ((value >= 0) ? ((value > 4) ? 4 : value) : 0);
                if (filter != valueSnapshot)
                {
                    filter = valueSnapshot;
                    RebuildShown(false);
                }
            }
        }

        public LogStreamView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            AutoScroll = true;
            BackColor = Theme.Inset;
            base.TabStop = true;
        }

        public bool SetText(string text)
        {
            text = text ?? "";
            if (source == text)
            {
                return false;
            }
            List<LogEventEntry> list = ParseEvents(text);
            CarrySessionAssociations(list);
            source = text;
            all.Clear();
            int warningCount = (ErrorCount = 0);
            WarningCount = warningCount;
            for (int listIndex = list.Count - 1; listIndex >= 0; listIndex--)
            {
                LogEventEntry logEventEntry = list[listIndex];
                all.Add(logEventEntry);
                if (logEventEntry.Severity == LogEventSeverity.Warning)
                {
                    WarningCount++;
                }
                else if (logEventEntry.Severity == LogEventSeverity.Error)
                {
                    ErrorCount++;
                }
            }
            RebuildShown(true);
            return true;
        }

        private void CarrySessionAssociations(IList<LogEventEntry> events)
        {
            Dictionary<string, Queue<LogEventEntry>> dictionary = new Dictionary<string, Queue<LogEventEntry>>(StringComparer.Ordinal);
            for (int allIndex = all.Count - 1; allIndex >= 0; allIndex--)
            {
                Queue<LogEventEntry> value;
                if (!dictionary.TryGetValue(all[allIndex].Raw, out value))
                {
                    value = new Queue<LogEventEntry>();
                    dictionary[all[allIndex].Raw] = value;
                }
                value.Enqueue(all[allIndex]);
            }
            string sessionTokenValue = "";
            string sessionName = "";
            string phaseValue = "";
            foreach (LogEventEntry @event in events)
            {
                Queue<LogEventEntry> value2;
                LogEventEntry logEventEntry = ((dictionary.TryGetValue(@event.Raw, out value2) && value2.Count > 0) ? value2.Dequeue() : null);
                if (logEventEntry != null && logEventEntry.SessionToken.Length > 0 && (@event.SessionToken.Length == 0 || (@event.Phase == "fragment" && @event.SessionToken == logEventEntry.SessionToken)))
                {
                    @event.SessionToken = logEventEntry.SessionToken;
                    @event.SessionName = logEventEntry.SessionName;
                    @event.Phase = logEventEntry.Phase;
                }
                else if (logEventEntry == null && @event.SessionToken.Length == 0 && sessionTokenValue.Length > 0)
                {
                    switch (phaseValue)
                    {
                    case "active":
                    case "restore":
                    case "fragment":
                        @event.SessionToken = sessionTokenValue;
                        @event.SessionName = sessionName;
                        @event.Phase = phaseValue;
                        break;
                    }
                }
                if (@event.SessionToken.Length != 0)
                {
                    sessionTokenValue = @event.SessionToken;
                    sessionName = @event.SessionName;
                    phaseValue = ((@event.Phase == "start") ? "active" : ((@event.Phase == "end") ? "restore" : @event.Phase));
                }
            }
        }

        internal static List<LogEventEntry> ParseEvents(string text)
        {
            List<LogEventEntry> list = new List<LogEventEntry>();
            string[] replaceParts = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < replaceParts.Length; i++)
            {
                string trimmed = replaceParts[i].TrimEnd();
                if (trimmed.Length == 0)
                {
                    continue;
                }
                if (trimmed.IndexOf("#< CLIXML", StringComparison.Ordinal) >= 0 && i + 1 < replaceParts.Length && replaceParts[i + 1].TrimStart().StartsWith("<Objs", StringComparison.Ordinal))
                {
                    do
                    {
                        trimmed = trimmed + "\n" + replaceParts[++i];
                    }
                    while (trimmed.IndexOf("</Objs>", StringComparison.Ordinal) < 0 && i + 1 < replaceParts.Length && replaceParts[i + 1].TrimStart().StartsWith("<", StringComparison.Ordinal));
                }
                list.Add(Parse(trimmed));
            }
            LogEventProjection.AssignSessions(list);
            return list;
        }

        private ViewAnchor CaptureAnchor()
        {
            int offsetValue = Math.Max(0, -base.AutoScrollPosition.Y);
            int rowValue = Math.Min(groups.Count - 1, offsetValue / Math.Max(1, RowH));
            ViewAnchor viewAnchor = new ViewAnchor();
            viewAnchor.Row = rowValue;
            viewAnchor.Pixel = offsetValue % Math.Max(1, RowH);
            viewAnchor.Offset = offsetValue;
            viewAnchor.Key = ((rowValue >= 0) ? groups[rowValue].StableKey : "");
            viewAnchor.Raw = ((rowValue >= 0) ? groups[rowValue].Raw : "");
            viewAnchor.SelectedKey = ((selected >= 0 && selected < groups.Count) ? groups[selected].StableKey : "");
            viewAnchor.SelectedRaw = SelectedRaw;
            return viewAnchor;
        }

        private int FindEntry(string key, string raw)
        {
            if (!string.IsNullOrEmpty(key))
            {
                for (int i = 0; i < groups.Count; i++)
                {
                    if (groups[i].StableKey == key)
                    {
                        return i;
                    }
                }
            }
            if (!string.IsNullOrEmpty(raw))
            {
                for (int j = 0; j < groups.Count; j++)
                {
                    if (groups[j].Raw == raw)
                    {
                        return j;
                    }
                }
            }
            return -1;
        }

        private void RebuildShown(bool preserve)
        {
            ViewAnchor anchor = (preserve ? CaptureAnchor() : null);
            var chronological = new List<LogEventEntry>(all);
            chronological.Reverse();
            groups.Clear();
            groups.AddRange(ProjectTechnical(chronological));
            int groupWarningCount = (GroupErrorCount = 0);
            GroupWarningCount = groupWarningCount;
            foreach (LogEventEntry group4 in groups)
            {
                if (group4.Severity == LogEventSeverity.Warning)
                {
                    GroupWarningCount++;
                }
                else if (group4.Severity == LogEventSeverity.Error)
                {
                    GroupErrorCount++;
                }
            }
            RestoreView(anchor);
        }

        private List<LogEventEntry> ProjectTechnical(IList<LogEventEntry> chronological)
        {
            var result = new List<LogEventEntry>();
            string session = LogEventProjection.SelectSession(chronological, SessionToken);
            hasDiagnosticSession = session.Length != 0;
            if (filter == 4 && !hasDiagnosticSession) return result;
            int start = -1, end = chronological.Count;
            for (int i = 0; i < chronological.Count; i++)
            {
                LogEventEntry entry = chronological[i];
                if (entry.SessionToken == session && start < 0) start = i;
                else if (start >= 0 && entry.SessionToken.Length > 0 && entry.SessionToken != session && entry.Phase == "start")
                {
                    end = i;
                    break;
                }
            }
            var occurrences = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < chronological.Count; i++)
            {
                LogEventEntry entry = chronological[i];
                bool issue = entry.Severity == LogEventSeverity.Warning || entry.Severity == LogEventSeverity.Error;
                if ((filter == 1 && !issue) || (filter == 2 && entry.Severity != LogEventSeverity.Error)
                    || (filter == 3 && entry.Module != Lang.T("auto.log.module"))
                    || (filter == 4 && (issue != issuesOnly || start < 0 || entry.SessionToken != session
                        && (!issue || entry.SessionToken.Length != 0 || i < start || i >= end)))) continue;
                string key = "raw:" + entry.SessionToken + "\u001f" + entry.Raw;
                int occurrence;
                occurrences.TryGetValue(key, out occurrence);
                occurrences[key] = occurrence + 1;
                entry.StableKey = key + "\u001f" + occurrence.ToString(CultureInfo.InvariantCulture);
                result.Add(entry);
            }
            result.Reverse();
            return result;
        }

        private void RestoreView(ViewAnchor anchor)
        {
            selected = ((anchor == null) ? (-1) : FindEntry(anchor.SelectedKey, anchor.SelectedRaw));
            base.AutoScrollMinSize = new Size(0, Math.Max(base.ClientSize.Height, groups.Count * RowH + Theme.S(10)));
            if (anchor != null && anchor.Offset > 0)
            {
                int entry = FindEntry(anchor.Key, anchor.Raw);
                if (entry < 0)
                {
                    entry = Math.Min(Math.Max(0, anchor.Row), Math.Max(0, groups.Count - 1));
                }
                int desiredScroll = entry * RowH + anchor.Pixel;
                int maximumScroll = Math.Max(0, base.AutoScrollMinSize.Height - base.ClientSize.Height);
                base.AutoScrollPosition = new Point(0, Math.Min(desiredScroll, maximumScroll));
            }
            else
            {
                base.AutoScrollPosition = Point.Empty;
            }
            Invalidate();
        }

        internal static LogEventEntry Parse(string line)
        {
            LogEventEntry logEventEntry = new LogEventEntry();
            logEventEntry.Raw = line;
            LogEventEntry logEventEntry2 = logEventEntry;
            string body = line.Trim();
            DateTime result;
            if (line.Length >= 19 && DateTime.TryParseExact(line.Substring(0, 19), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out result))
            {
                logEventEntry2.Date = result.ToString("MM-dd");
                logEventEntry2.Time = result.ToString("HH:mm:ss");
                logEventEntry2.Timestamp = result;
                body = line.Substring(19).Trim();
            }
            logEventEntry2.Severity = ClassifyLine(body, out body);
            int matchIndex = body.IndexOf("#< CLIXML", StringComparison.Ordinal);
            if (matchIndex >= 0)
            {
                body = body.Substring(0, matchIndex).TrimEnd() + " " + PsRunner.NormalizeError(body.Substring(matchIndex));
            }
            // 页面显示归一化后的错误文字 原始 XML 只留在 Raw 里 语言转换照常交给 DisplayBody
            string display = line;
            int rawXml = line.IndexOf("#< CLIXML", StringComparison.Ordinal);
            if (rawXml >= 0) display = line.Substring(0, rawXml).TrimEnd() + " " + PsRunner.NormalizeError(line.Substring(rawXml));
            if (body.StartsWith("AUTO [", StringComparison.Ordinal))
            {
                int matchIndex2 = body.IndexOf(']', 6);
                int matchIndex3 = ((matchIndex2 >= 0) ? body.IndexOf('|', matchIndex2 + 1) : (-1));
                if (matchIndex3 > matchIndex2 + 1)
                {
                    string key = body.Substring(matchIndex2 + 1, matchIndex3 - matchIndex2 - 1).Trim();
                    string substringTrimmed = body.Substring(matchIndex3 + 1).Trim();
                    logEventEntry2.Module = Lang.T("auto.log.module");
                    logEventEntry2.Message = LogText.DisplayBody(display);
                    return logEventEntry2;
                }
            }
            int matchIndex4 = body.IndexOf(' ');
            if (matchIndex4 > 0 && matchIndex4 <= 16)
            {
                logEventEntry2.Module = body.Substring(0, matchIndex4).Trim().ToUpperInvariant();
                logEventEntry2.Message = body.Substring(matchIndex4 + 1).Trim();
            }
            else
            {
                logEventEntry2.Module = Lang.T("v20.log.system");
                logEventEntry2.Message = body;
            }
            if (logEventEntry2.Message.Length == 0)
            {
                logEventEntry2.Message = body;
            }
            logEventEntry2.Module = LogText.Module(logEventEntry2.Module);
            logEventEntry2.Message = LogText.DisplayBody(display);
            return logEventEntry2;
        }

        internal static LogEventSeverity ClassifyLine(string text, out string body)
        { return LogText.ClassifyLine(text, out body); }

        internal static Color SeverityColor(LogEventSeverity value)
        {
            switch (value)
            {
            case LogEventSeverity.Error:
                return Color.FromArgb(201, 52, 65);
            case LogEventSeverity.Warning:
                return Theme.Warning;
            case LogEventSeverity.Success:
                return Theme.Green;
            default:
                return Theme.Accent;
            }
        }

        internal static Color DiagnosticLabelColor(LogEventSeverity value, bool normalInformation)
        {
            return normalInformation && (value == LogEventSeverity.Info || value == LogEventSeverity.Success)
                ? Theme.Green : SeverityColor(value);
        }

        internal static string SeverityCode(LogEventSeverity value)
        {
            switch (value)
            {
            case LogEventSeverity.Error:
                return Lang.Text("失败", "FAIL");
            case LogEventSeverity.Warning:
                return Lang.Text("警告", "WARN");
            case LogEventSeverity.Success:
                return Lang.Text("成功", "PASS");
            default:
                return Lang.Text("信息", "INFO");
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            int maxRatio = (e.Y - base.AutoScrollPosition.Y) / Math.Max(1, RowH);
            if (maxRatio >= 0 && maxRatio < groups.Count)
            {
                selected = maxRatio;
                Focus();
                Invalidate();
            }
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            string selectedRaw = SelectedRaw;
            if (selectedRaw.Length > 0)
            {
                try
                {
                    Clipboard.SetText(selectedRaw);
                }
                catch
                {
                }
            }
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            base.AutoScrollMinSize = new Size(0, Math.Max(base.ClientSize.Height, groups.Count * RowH + Theme.S(10)));
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Backdrop.AppliesTo(this))
            {
                Backdrop.Paint(e.Graphics, this, e.ClipRectangle);
            }
            else
            {
                base.OnPaintBackground(e);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics graphics = e.Graphics;
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            int top = base.AutoScrollPosition.Y;
            int lowerBound = Math.Max(0, -top / Math.Max(1, RowH));
            int countLimit = Math.Min(groups.Count, lowerBound + base.ClientSize.Height / Math.Max(1, RowH) + 2);
            if (groups.Count == 0)
            {
                string emptyKey = "rep.log.none";
                if (filter == 4)
                    emptyKey = hasDiagnosticSession ? (issuesOnly ? "log.issues.empty" : "log.normal.empty") : "log.latest.empty";
                TextRenderer.DrawText(graphics, Lang.Ui(emptyKey), Theme.UI(10f, true), base.ClientRectangle, Theme.Faint, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                return;
            }
            for (int i = lowerBound; i < countLimit; i++)
            {
                DrawEntry(graphics, groups[i], i, top + i * RowH);
            }
        }

        private void DrawEntry(Graphics g, LogEventEntry entry, int index, int y)
        {
            int scaledDimension = Theme.S(8);
            int remainingRowH = RowH - Theme.S(6);
            int remainingWidth = base.ClientSize.Width - Theme.S(4);
            Rectangle r = new Rectangle(scaledDimension, y + Theme.S(3), remainingWidth - scaledDimension * 2, remainingRowH);
            LogEventSeverity value = entry.Severity;
            bool normalInformation = filter == 4 && !issuesOnly;
            Color color = DiagnosticLabelColor(value, normalInformation);
            Color baseFill = ((index == selected) ? Col.Lerp(Theme.Card, color, 0.11f) : Col.Lerp(Theme.Card, Theme.Inset, ((index & 1) == 0) ? 0.06f : 0.16f));
            using (GraphicsPath path = Theme.TechPath(r, Theme.S(8)))
            {
                using (SolidBrush brush = new SolidBrush(Backdrop.CardFill(this, baseFill)))
                {
                    g.FillPath(brush, path);
                }
                using (Pen pen = new Pen((index == selected) ? Col.Alpha(color, 170) : Theme.Stroke))
                {
                    g.DrawPath(pen, path);
                }
            }
            using (Pen pen2 = new Pen(color, Math.Max(1.5f, Theme.S(2))))
            {
                g.DrawLine(pen2, r.Left, r.Top + Theme.S(11), r.Left, r.Bottom - Theme.S(11));
            }
            int left = r.Left + Theme.S(24);
            using (Pen pen3 = new Pen(Col.Alpha(Theme.StrokeHi, 80)))
            {
                g.DrawLine(pen3, left, r.Top, left, r.Bottom);
            }
            using (SolidBrush brush2 = new SolidBrush(Col.Alpha(color, 36)))
            {
                g.FillEllipse(brush2, left - Theme.S(7), r.Top + Theme.S(25) - Theme.S(7), Theme.S(14), Theme.S(14));
            }
            using (SolidBrush brush3 = new SolidBrush(color))
            {
                g.FillEllipse(brush3, left - Theme.S(3), r.Top + Theme.S(25) - Theme.S(3), Theme.S(6), Theme.S(6));
            }
            int leftOffset = r.Left + Theme.S(42);
            TextRenderer.DrawText(g, entry.Time, Theme.Mono(8f), new Rectangle(leftOffset, r.Top + Theme.S(9), Theme.S(76), Theme.S(19)), Theme.Fg, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, entry.Date, Theme.Mono(6.4f), new Rectangle(leftOffset, r.Top + Theme.S(30), Theme.S(76), Theme.S(16)), Theme.Faint, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            Rectangle moduleBadge = new Rectangle(r.Left + Theme.S(122), r.Top + Theme.S(17), Theme.S(100), Theme.S(27));
            DrawOutlinedLabel(g, moduleBadge, entry.Module, color);
            int leftOffset2 = r.Left + Theme.S(240);
            int scaledDimension3 = Theme.S(52);
            TextRenderer.DrawText(g, entry.Message, Theme.UI(8.4f, false), new Rectangle(leftOffset2, r.Top + Theme.S(10), Math.Max(40, r.Right - leftOffset2 - scaledDimension3 - Theme.S(18)), r.Height - Theme.S(18)), Theme.Fg, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            Rectangle badge = new Rectangle(r.Right - scaledDimension3 - Theme.S(10), r.Top + Theme.S(8), scaledDimension3, Theme.S(18));
            if (normalInformation)
            {
                DrawOutlinedLabel(g, badge, SeverityCode(value), color);
                return;
            }
            TextFormatFlags alignment = TextFormatFlags.Right;
            Font badgeFont = Theme.Mono(6.3f);
            if (value == LogEventSeverity.Error)
            {
                using (GraphicsPath path = Theme.TechPath(badge, Theme.S(4)))
                using (SolidBrush brush = new SolidBrush(color))
                    g.FillPath(brush, path);
                color = Color.White;
                alignment = TextFormatFlags.HorizontalCenter;
                badgeFont = Theme.UI(7.5f, true);
            }
            TextRenderer.DrawText(g, SeverityCode(value), badgeFont, badge, color, alignment | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        private static void DrawOutlinedLabel(Graphics graphics, Rectangle bounds, string text, Color color)
        {
            using (GraphicsPath path = Theme.TechPath(bounds, Theme.S(6)))
            using (SolidBrush brush = new SolidBrush(Col.Alpha(color, Theme.LightMode ? 22 : 30)))
            using (Pen outline = new Pen(Col.Alpha(color, 110)))
            {
                graphics.FillPath(brush, path);
                graphics.DrawPath(outline, path);
            }
            TextRenderer.DrawText(graphics, text, Theme.UI(7.5f, true), bounds, color,
                TextFormatFlags.EndEllipsis | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }
}
