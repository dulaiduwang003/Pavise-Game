using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace PaviseApp
{
    internal enum CreditKind { Creator, Contributor, Supporter }

    internal sealed class Contributor
    {
        internal CreditKind Kind;
        internal string Name, DisplayName, AvatarPath, NoteZh, NoteEn;
        internal byte[] Avatar;

        // 卡片上显示的名字 贡献者可另设显示名 主页仍按登录名
        internal string Shown { get { return string.IsNullOrEmpty(DisplayName) ? Name : DisplayName; } }

        // 支持者没有主页 创建者和贡献者的名字就是 GitHub 登录名
        internal string Url { get { return Kind == CreditKind.Supporter ? null : "https://github.com/" + Name; } }

        internal string Note
        {
            get
            {
                int language = Lang.Effective;
                bool chinese = language == Lang.Chinese || language == Lang.TraditionalChinese;
                string note = chinese ? NoteZh : NoteEn;
                if (string.IsNullOrEmpty(note))
                    note = Kind == CreditKind.Creator ? (chinese ? "作者" : "Author") : (chinese ? "贡献者" : "Contributor");
                return language == Lang.TraditionalChinese ? Lang.ToTraditionalChinese(note) : note;
            }
        }
    }

    // 名单由官网部署时生成 软件只读官网副本并缓存到数据目录 读不到时用内置名单
    internal static class ContributorsFeed
    {
        internal const string FileName = "contributors.txt";
        internal const int MaxAvatarBytes = 65536;
        private const int MaxEntries = 300, MaxNote = 120, MaxName = 32, MaxFileBytes = 131072;
        private static readonly Regex LoginPattern = new Regex(@"\A[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}\z");
        private static readonly Regex ContributorAvatar = new Regex(@"\A/assets/contributors/[A-Za-z0-9-]{1,39}\.(?:png|jpg)\z");
        private static readonly Regex SupporterAvatar = new Regex(@"\A/assets/supporters/[0-9a-f]{12}\.jpg\z");
        private static readonly TimeSpan RefreshAge = TimeSpan.FromHours(6);
        private static int refreshed;

        internal static List<Contributor> BuiltIn()
        {
            var list = new List<Contributor> { Entry(CreditKind.Creator, "dulaiduwang003") };
            foreach (string login in new[] { "jcfun", "Psyducks2", "ElliotZhang-cd" }) list.Add(Entry(CreditKind.Contributor, login));
            Contributor wuyouyu = Entry(CreditKind.Contributor, "wuyouyu");
            wuyouyu.DisplayName = "无忧鱼";
            list.Add(wuyouyu);
            foreach (string name in new[] { "aaa", "ASCII", "Clearlove", "Jackey", "JOJO", "Klaus L", "Memory°", "Xiaoximana", "Yu7", "zhang",
                "七安", "云深不知处", "冰葡萄", "匆忙Forever", "吃个汉堡", "夏目", "夜与星辰", "小阳同志", "暮", "灿烂小太阳",
                "牧马戎歌", "狸郎中Foxy", "雾间凛", "🐑" })
                list.Add(Entry(CreditKind.Supporter, name));
            return list;
        }

        private static Contributor Entry(CreditKind kind, string name)
        { return new Contributor { Kind = kind, Name = name, AvatarPath = "" }; }

        // 每行 类型 名字 头像路径 中文身份 英文身份 用制表符分隔 创建者和贡献者可再跟一列显示名 井号开头是注释 任何一行不合规整份作废
        internal static List<Contributor> Parse(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > MaxFileBytes) return null;
            var result = new List<Contributor>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (raw.Length == 0 || raw[0] == '#') continue;
                string[] fields = raw.Split('\t');
                if (fields.Length != 5 && fields.Length != 6) return null;
                CreditKind kind;
                if (fields[0] == "creator") kind = CreditKind.Creator;
                else if (fields[0] == "contributor") kind = CreditKind.Contributor;
                else if (fields[0] == "supporter") kind = CreditKind.Supporter;
                else return null;
                string name = fields[1], avatar = fields[2];
                bool supporter = kind == CreditKind.Supporter;
                if (supporter ? !CleanText(name, MaxName) || name.Trim().Length == 0 || name.Trim() != name : !LoginPattern.IsMatch(name)) return null;
                if (avatar.Length != 0 && !(supporter ? SupporterAvatar : ContributorAvatar).IsMatch(avatar)) return null;
                if (!CleanText(fields[3], MaxNote) || !CleanText(fields[4], MaxNote)) return null;
                string display = fields.Length == 6 ? fields[5] : null;
                if (display != null && (supporter || !CleanText(display, MaxName) || display.Trim().Length == 0 || display.Trim() != display)) return null;
                if (!seen.Add(fields[0] + "\n" + name)) return null;
                result.Add(new Contributor { Kind = kind, Name = name, DisplayName = display, AvatarPath = avatar, NoteZh = fields[3], NoteEn = fields[4] });
                if (result.Count > MaxEntries) return null;
            }
            return result.Count == 0 ? null : result;
        }

        private static bool CleanText(string text, int max)
        {
            if (text.Length > max) return false;
            foreach (char c in text) if (char.IsControl(c)) return false;
            return true;
        }

        private static string CacheDirectory
        { get { return string.IsNullOrEmpty(Paths.Data) ? null : Path.Combine(Paths.Data, "contributors"); } }

        // 缓存可用就用缓存 否则内置名单 头像缺失或读不出的显示首字
        internal static List<Contributor> Load()
        {
            try
            {
                string directory = CacheDirectory;
                string file = directory == null ? null : Path.Combine(directory, FileName);
                List<Contributor> cached = file != null && File.Exists(file) ? Parse(File.ReadAllText(file, Encoding.UTF8)) : null;
                if (cached == null) return BuiltIn();
                // 创建者 代码贡献者 其他贡献者 同类保持官网给的顺序
                cached = cached.OrderBy(item => (int)item.Kind).ToList();
                foreach (Contributor item in cached)
                {
                    if (item.AvatarPath.Length == 0) continue;
                    string avatar = AvatarFile(directory, item.AvatarPath);
                    if (File.Exists(avatar) && new FileInfo(avatar).Length <= MaxAvatarBytes) item.Avatar = File.ReadAllBytes(avatar);
                }
                return cached;
            }
            catch { return BuiltIn(); }
        }

        // 缓存文件名取头像路径里的文件名 支持者的是名字哈希 不会出现中文路径
        private static string AvatarFile(string directory, string avatarPath)
        { return Path.Combine(directory, Path.GetFileNameWithoutExtension(avatarPath).ToLowerInvariant() + ".avatar"); }

        // 每个进程最多取一次 缓存不到 6 小时不取 失败保留原缓存
        // 名单到手先回调一次 头像并行下载 每下完一批再回调 已缓存且不到 7 天的头像不重下
        internal static void RefreshAsync(Action<List<Contributor>> done)
        {
            if (Interlocked.Exchange(ref refreshed, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string directory = CacheDirectory;
                    if (directory == null) return;
                    string file = Path.Combine(directory, FileName);
                    if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < RefreshAge) return;
                    string text = UpdateChecker.FetchWebsiteText("/" + FileName);
                    List<Contributor> list = Parse(text);
                    if (list == null) return;
                    Directory.CreateDirectory(directory);
                    WriteAtomic(file, Encoding.UTF8.GetBytes(text));
                    Notify(done);
                    var pending = new List<string>();
                    foreach (Contributor item in list)
                    {
                        if (item.AvatarPath.Length == 0) continue;
                        string target = AvatarFile(directory, item.AvatarPath);
                        if (!File.Exists(target) || DateTime.UtcNow - File.GetLastWriteTimeUtc(target) > AvatarAge) pending.Add(item.AvatarPath);
                    }
                    if (pending.Count == 0) return;
                    ServicePointManager.FindServicePoint(new Uri("https://pavise.club/")).ConnectionLimit = Math.Max(AvatarWorkers,
                        ServicePointManager.FindServicePoint(new Uri("https://pavise.club/")).ConnectionLimit);
                    long lastNotify = DateTime.UtcNow.Ticks;
                    Parallel.ForEach(pending, new ParallelOptions { MaxDegreeOfParallelism = AvatarWorkers }, delegate(string avatarPath)
                    {
                        try
                        {
                            byte[] bytes = UpdateChecker.FetchBytes("https://pavise.club" + avatarPath, MaxAvatarBytes);
                            if (bytes == null || !IsImage(bytes)) return;
                            WriteAtomic(AvatarFile(directory, avatarPath), bytes);
                            long now = DateTime.UtcNow.Ticks, last = Interlocked.Read(ref lastNotify);
                            if (now - last >= NotifyInterval.Ticks && Interlocked.CompareExchange(ref lastNotify, now, last) == last) Notify(done);
                        }
                        catch { }
                    });
                    Notify(done);
                }
                catch { }
            });
        }

        private const int AvatarWorkers = 6;
        private static readonly TimeSpan AvatarAge = TimeSpan.FromDays(7);
        private static readonly TimeSpan NotifyInterval = TimeSpan.FromMilliseconds(300);

        private static void Notify(Action<List<Contributor>> done)
        {
            if (done == null) return;
            try { done(Load()); } catch { }
        }

        internal static bool IsImage(byte[] bytes)
        {
            try
            {
                using (var stream = new MemoryStream(bytes))
                using (Image image = Image.FromStream(stream, false, true))
                    return image.Width > 0 && image.Width <= 512 && image.Height > 0 && image.Height <= 512;
            }
            catch { return false; }
        }

        private static void WriteAtomic(string path, byte[] bytes)
        {
            string temporary = path + ".tmp";
            File.WriteAllBytes(temporary, bytes);
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
        }
    }
}
