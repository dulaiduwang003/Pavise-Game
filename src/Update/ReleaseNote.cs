using System.Text;

namespace PaviseApp
{
    internal sealed class ReleaseNote
    {
        public readonly string Version;

        public readonly string Date;

        private readonly string[][] items;

        private readonly string[] introduction;

        private readonly string[][] notices;

        public int NoticeCount
        {
            get { return notices == null ? 0 : notices.Length; }
        }

        public string Introduction
        {
            get { return Localized(introduction); }
        }

        public string Tag
        {
            get
            {
                return "v" + Version;
            }
        }

        public int Count
        {
            get
            {
                if (items != null)
                {
                    return items.Length;
                }
                return 0;
            }
        }

        public ReleaseNote(string version, string date, string[][] entries)
            : this(version, date, null, null, entries)
        {
        }

        public ReleaseNote(string version, string date, string[] opening, string[][] warnings, string[][] entries)
        {
            Version = version;
            Date = date;
            introduction = opening;
            notices = warnings;
            items = entries;
        }

        public string Item(int index)
        {
            if (items == null || index < 0 || index >= items.Length)
            {
                return "";
            }
            return Localized(items[index]);
        }

        public string Notice(int index)
        {
            return notices == null || index < 0 || index >= notices.Length ? "" : Localized(notices[index]);
        }

        internal static string[] Split(string entry)
        {
            int gap = entry.IndexOf("    ", System.StringComparison.Ordinal);
            return gap < 0 ? new[] { "", entry } : new[] { entry.Substring(0, gap), entry.Substring(gap).Trim() };
        }

        internal string FormatTitle()
        {
            return Lang.F("notes.title", Tag, Date);
        }

        internal string FormatBody()
        {
            var body = new StringBuilder();
            string opening = Introduction;
            if (!string.IsNullOrEmpty(opening))
                body.AppendLine(opening).AppendLine();
            for (int i = 0; i < NoticeCount; i++)
                body.AppendLine(Notice(i));
            if (NoticeCount > 0) body.AppendLine();
            for (int i = 0; i < Count; i++)
                body.AppendLine(Item(i));
            return body.ToString().TrimEnd();
        }

        private static string Localized(string[] entries)
        {
            if (entries == null || entries.Length == 0) return "";
            int language = Lang.Effective;
            if (language >= 0 && language < entries.Length && !string.IsNullOrEmpty(entries[language]))
                return entries[language];
            if (language == Lang.TraditionalChinese) return Lang.ToTraditionalChinese(entries[Lang.Chinese]);
            if (language == Lang.Portuguese && entries.Length > Lang.English && !string.IsNullOrEmpty(entries[Lang.English]))
                return Lang.TranslateEnglish(entries[Lang.English]);
            return entries[Lang.Chinese];
        }
    }
}
