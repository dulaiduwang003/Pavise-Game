using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;

namespace PaviseApp
{
    // 贡献者卡片墙 头像圆形裁切 读不出头像时画首字母 点卡片打开对方的 GitHub 主页
    internal sealed class ContributorWall : Control
    {
        private sealed class Card
        {
            internal Contributor Person;
            internal Image Avatar;
            internal Rectangle Bounds;
        }

        private readonly List<Card> cards = new List<Card>();
        private int hover = -1;

        internal Action<string> OpenRequested;

        internal ContributorWall()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            AccessibleRole = AccessibleRole.List;
            TabStop = false;
        }

        private static int CardWidth { get { return Theme.S(236); } }
        private static int CardHeight { get { return Theme.S(76); } }
        private static int Gap { get { return Theme.S(12); } }

        internal int Count { get { return cards.Count; } }

        // 名单没变时只换有变化的头像 不重排不重建 返回 true 表示名单变了需要重新排版
        internal bool SetPeople(List<Contributor> people)
        {
            people = people ?? new List<Contributor>();
            if (SameRoster(people))
            {
                bool redraw = false;
                for (int i = 0; i < cards.Count; i++)
                {
                    if (SameBytes(cards[i].Person.Avatar, people[i].Avatar)) continue;
                    Image old = cards[i].Avatar;
                    cards[i].Avatar = Decode(people[i].Avatar);
                    cards[i].Person = people[i];
                    if (old != null) old.Dispose();
                    redraw = true;
                }
                if (redraw) Invalidate();
                return false;
            }
            foreach (Card card in cards) if (card.Avatar != null) card.Avatar.Dispose();
            cards.Clear();
            var names = new List<string>();
            foreach (Contributor person in people ?? new List<Contributor>())
            {
                cards.Add(new Card { Person = person, Avatar = Decode(person.Avatar) });
                names.Add(person.Shown);
            }
            hover = -1;
            AccessibleDescription = string.Join(", ", names.ToArray());
            Arrange();
            Invalidate();
            return true;
        }

        private bool SameRoster(List<Contributor> people)
        {
            if (people.Count != cards.Count || cards.Count == 0) return false;
            for (int i = 0; i < cards.Count; i++)
            {
                Contributor a = cards[i].Person, b = people[i];
                if (a.Kind != b.Kind || a.Name != b.Name || a.Shown != b.Shown || a.Note != b.Note) return false;
            }
            return true;
        }

        private static bool SameBytes(byte[] a, byte[] b)
        {
            if (a == b) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) return false;
            return true;
        }

        private static Image Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                using (var stream = new MemoryStream(bytes))
                using (Image image = Image.FromStream(stream, false, true))
                    return new Bitmap(image);
            }
            catch { return null; }
        }

        internal int PreferredHeightFor(int width)
        {
            if (cards.Count == 0) return 0;
            int columns = Columns(width);
            int rows = (cards.Count + columns - 1) / columns;
            return rows * CardHeight + (rows - 1) * Gap;
        }

        private static int Columns(int width)
        { return Math.Max(1, (width + Gap) / (CardWidth + Gap)); }

        private void Arrange()
        {
            int columns = Columns(Width);
            int cardWidth = Math.Max(Theme.S(160), (Width - (columns - 1) * Gap) / columns);
            for (int i = 0; i < cards.Count; i++)
                cards[i].Bounds = new Rectangle(i % columns * (cardWidth + Gap), i / columns * (CardHeight + Gap), cardWidth, CardHeight);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Arrange();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            // 支持者没有主页 不高亮也不能点
            int index = cards.FindIndex(card => card.Person.Url != null && card.Bounds.Contains(e.Location));
            if (index == hover) return;
            hover = index;
            Cursor = index >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hover < 0) return;
            hover = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left) return;
            int index = cards.FindIndex(card => card.Person.Url != null && card.Bounds.Contains(e.Location));
            if (index >= 0 && OpenRequested != null) OpenRequested(cards[index].Person.Url);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            int avatar = Theme.S(48), pad = Theme.S(14);
            // Theme.UI 返回缓存字体 不能释放
            Font name = Theme.UI(10f, true), note = Theme.UI(8.5f, false);
            {
                for (int i = 0; i < cards.Count; i++)
                {
                    Card card = cards[i];
                    Rectangle box = card.Bounds;
                    PaintCard(g, box, card.Person.Url != null, i == hover);
                    var circle = new Rectangle(box.X + pad, box.Y + (box.Height - avatar) / 2, avatar, avatar);
                    if (card.Avatar != null)
                    {
                        using (var clip = new GraphicsPath())
                        {
                            clip.AddEllipse(circle);
                            GraphicsState state = g.Save();
                            g.SetClip(clip);
                            g.DrawImage(card.Avatar, circle);
                            g.Restore(state);
                        }
                    }
                    else
                    {
                        using (var brush = new SolidBrush(Theme.Accent)) g.FillEllipse(brush, circle);
                        TextRenderer.DrawText(g, StringInfo.GetNextTextElement(card.Person.Shown).ToUpperInvariant(), name, circle, Theme.Bg,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                    }
                    using (var ring = new Pen(card.Person.Url != null ? Col.Alpha(Theme.Accent, 200) : Theme.StrokeHi, card.Person.Url != null ? Math.Max(1, Theme.S(2)) : 1))
                        g.DrawEllipse(ring, circle);
                    int textX = circle.Right + Theme.S(12), textWidth = Math.Max(1, box.Right - pad - textX);
                    // 有 GitHub 主页的在名字后面画 GitHub 标志 名字过长时先给标志留位置
                    bool github = card.Person.Url != null;
                    int mark = Theme.S(14), markGap = Theme.S(6);
                    int nameWidth = github ? Math.Max(1, textWidth - mark - markGap) : textWidth;
                    // 名字和标志用同一套对齐 都在这一行里垂直居中 量宽和画字的标志位一致
                    var nameBox = new Rectangle(textX, box.Y + Theme.S(14), nameWidth, Theme.S(24));
                    const TextFormatFlags line = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
                    TextRenderer.DrawText(g, card.Person.Shown, name, nameBox, i == hover ? Theme.Accent : Theme.Fg, line | TextFormatFlags.EndEllipsis);
                    if (github)
                    {
                        int drawn = Math.Min(nameWidth, TextRenderer.MeasureText(g, card.Person.Shown, name, new Size(int.MaxValue, nameBox.Height), line).Width);
                        GithubMark.Fill(g, new RectangleF(textX + drawn + markGap, nameBox.Y + (nameBox.Height - mark) / 2f, mark, mark), Theme.Accent);
                    }
                    TextRenderer.DrawText(g, Lang.Effective == Lang.Portuguese ? Lang.TranslateEnglish(card.Person.Note) : card.Person.Note, note, new Rectangle(textX, box.Y + Theme.S(40), textWidth, Theme.S(20)),
                        Theme.Dim, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
                }
            }
        }

        // 卡片都是切角外形加淡斜纹 代码贡献者再加强调色斜条 强调色边框和切角高光
        private static void PaintCard(Graphics g, Rectangle box, bool github, bool hover)
        {
            int cut = Theme.S(12);
            // 描边落在像素中心 右边和下边各收一像素 否则最外一圈被裁掉
            box = new Rectangle(box.X, box.Y, box.Width - 1, box.Height - 1);
            using (GraphicsPath shape = Theme.TechPath(box, cut))
            {
                Color face = github ? Col.Lerp(Theme.Bg, Theme.Accent, hover ? 0.10f : 0.05f) : hover ? Col.Lerp(Theme.Bg, Theme.Accent, 0.04f) : Theme.Bg;
                using (var fill = new SolidBrush(face)) g.FillPath(fill, shape);
                GraphicsState state = g.Save();
                g.SetClip(shape, CombineMode.Intersect);
                int step = Math.Max(4, Theme.S(github ? 7 : 9));
                using (var mesh = new Pen(Col.Alpha(github ? Theme.Accent : Theme.StrokeHi, github ? 14 : 13)))
                    for (int x = box.Left - box.Height; x < box.Right; x += step)
                        g.DrawLine(mesh, x, box.Bottom, x + box.Height, box.Top);
                if (github)
                {
                    // 右侧一条斜向装甲条 从透明渐到强调色
                    int band = Theme.S(22), start = box.Right - box.Width * 38 / 100;
                    var points = new[]
                    {
                        new Point(start + box.Height, box.Top), new Point(start + box.Height + band, box.Top),
                        new Point(start + band, box.Bottom), new Point(start, box.Bottom)
                    };
                    var span = new Rectangle(start, box.Top, Math.Max(1, box.Right - start), box.Height);
                    using (var brush = new LinearGradientBrush(span, Col.Alpha(Theme.Accent, 6), Col.Alpha(Theme.Accent, hover ? 70 : 46), LinearGradientMode.Horizontal))
                        g.FillPolygon(brush, points);
                    using (var edge = new Pen(Col.Alpha(Theme.Accent, hover ? 150 : 100)))
                        g.DrawLine(edge, points[0], points[3]);
                }
                g.Restore(state);
                using (var border = new Pen(github ? Col.Alpha(Theme.Accent, hover ? 255 : 150) : hover ? Theme.Accent : Theme.Stroke))
                    g.DrawPath(border, shape);
                if (github)
                {
                    // 右上切角和左下切角各一段加粗高光
                    using (var corner = new Pen(Theme.Accent, Math.Max(2, Theme.S(2))))
                    {
                        g.DrawLine(corner, box.Right - cut, box.Top, box.Right, box.Top + cut);
                        g.DrawLine(corner, box.Left, box.Bottom - cut, box.Left + cut, box.Bottom);
                    }
                }
            }
        }


        protected override void Dispose(bool disposing)
        {
            if (disposing) foreach (Card card in cards) if (card.Avatar != null) card.Avatar.Dispose();
            base.Dispose(disposing);
        }
    }
}
