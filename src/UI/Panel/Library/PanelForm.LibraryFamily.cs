using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace PaviseApp
{
    // 游戏库按家族只留一张卡 同一个安装目录里的程序算同一个游戏
    // 添加时遇到已在库里的游戏 问用户换登记程序 仍然单独添加还是不加 已经重复的卡片在游戏数旁提示整理
    internal partial class PanelForm
    {
        private List<List<GameProfile>> libraryDuplicates = new List<List<GameProfile>>();
        private bool libraryCountClickBound;

        // 添加窗口和拖放共用 返回实际新增或改登记的数量
        private int AddGamesResolvingFamilies(IList<ScanHit> hits, out string lastError)
        {
            List<FamilyConflict> conflicts;
            int added = gameMode.AddScannedGames(hits, null, out lastError, out conflicts);
            foreach (FamilyConflict conflict in conflicts)
            {
                int choice = AskFamilyConflict(conflict);
                if (choice == 0)
                {
                    string error;
                    ProfileExecutableChange change = gameMode.SetProfileExecutable(conflict.OwnerId, conflict.Hit.Exe, out error);
                    if (change == ProfileExecutableChange.Changed) added++;
                    else if (change != ProfileExecutableChange.Unchanged) PaviseDialog.Warn(this, "PAVISE AUTO", ExecutableChangeText(change, error));
                }
                else if (choice == 1)
                {
                    string error;
                    List<FamilyConflict> ignored;
                    var allow = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { conflict.Hit.Exe };
                    added += gameMode.AddScannedGames(new List<ScanHit> { conflict.Hit }, allow, out error, out ignored);
                    if (!string.IsNullOrEmpty(error)) lastError = error;
                }
            }
            if (!gameMode.ProfileStoreSaveFailed)
            {
                RefreshGames();
                if (added > 0) Logger.Success(() => string.Format(Lang.T("scan.added"), added));
            }
            return added;
        }

        // 0 换登记程序 1 仍然单独添加 -1 不加
        private int AskFamilyConflict(FamilyConflict conflict)
        {
            string program = Path.GetFileName(conflict.Hit.Exe ?? "");
            string body = string.Format(Lang.Text("{0} 和游戏库里的「{1}」在同一个安装目录，是同一个游戏。游戏库里每个游戏只保留一张卡片。",
                "{0} shares an install folder with \"{1}\" in the library, so it is the same game. The library keeps one card per game."), program, conflict.OwnerName);
            string[] options =
            {
                string.Format(Lang.Text("把「{0}」的登记程序换成 {1}（名称和设置都保留）", "Register {1} for \"{0}\" instead (name and settings are kept)"), conflict.OwnerName, program),
                Lang.Text("仍然单独添加一张卡片", "Add it as a separate card anyway")
            };
            int picked = PickOption(Lang.Text("已在游戏库", "Already in the library"), body, options, 0, Lang.Text("确定", "OK"), Lang.Text("不添加", "Don't add"));
            return picked;
        }

        private static string ExecutableChangeText(ProfileExecutableChange change, string error)
        {
            switch (change)
            {
            case ProfileExecutableChange.InvalidExecutable: return string.IsNullOrEmpty(error) ? Lang.Text("这不是可用的游戏程序。", "This is not a usable game program.") : error;
            case ProfileExecutableChange.NotFound: return Lang.Text("这张卡片已经不在游戏库里。", "That card is no longer in the library.");
            case ProfileExecutableChange.Duplicate: return Lang.Text("游戏库里另一张卡片已经登记了这个程序。", "Another card in the library already registers this program.");
            default: return Lang.Text("游戏库保存失败，没有修改。", "The library could not be saved; nothing was changed.");
            }
        }

        // 一组选项里选一个 返回序号 取消返回 -1
        private int PickOption(string title, string body, string[] options, int initial, string okText, string cancelText)
        {
            var list = new TechListBox
            {
                BackColor = Theme.Card, ForeColor = Theme.Fg, BorderStyle = BorderStyle.None,
                DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = Math.Min(255, Theme.S(40)), IntegralHeight = false,
                Font = Theme.UI(9.5f, false)
            };
            foreach (string option in options) list.Items.Add(option);
            list.SelectedIndex = Math.Max(0, Math.Min(options.Length - 1, initial));
            list.DrawItem += delegate(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= list.Items.Count) return;
                bool selected = (e.State & DrawItemState.Selected) != 0;
                using (var fill = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(fill, e.Bounds);
                Rectangle marker = new Rectangle(e.Bounds.Left + Theme.S(10), e.Bounds.Top + (e.Bounds.Height - Theme.S(14)) / 2, Theme.S(14), Theme.S(14));
                using (var pen = new Pen(selected ? Theme.Accent : Theme.Stroke, Math.Max(1, Theme.S(2)))) e.Graphics.DrawEllipse(pen, marker);
                if (selected)
                {
                    Rectangle dot = Rectangle.Inflate(marker, -Theme.S(4), -Theme.S(4));
                    using (var brush = new SolidBrush(Theme.Accent)) e.Graphics.FillEllipse(brush, dot);
                }
                Rectangle text = new Rectangle(marker.Right + Theme.S(10), e.Bounds.Top, Math.Max(1, e.Bounds.Right - marker.Right - Theme.S(16)), e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, list.Items[e.Index].ToString(), list.Font, text, selected ? Theme.Fg : Theme.Dim,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            };
            int width = 520;
            list.Size = new Size(Theme.S(width) - Theme.S(26) * 2, Theme.S(40) * options.Length + Theme.S(4));
            bool accepted = PaviseDialog.Confirm(this, title, body, DlgKind.Info, list, width, okText, cancelText);
            return accepted && list.SelectedIndex >= 0 ? list.SelectedIndex : -1;
        }

        // 游戏数旁的整理提示 有重复时变成可点的强调色文字
        private void SyncLibraryDuplicates(List<GameProfile> profiles)
        {
            libraryDuplicates = GameMode.DuplicateFamilies(profiles);
            if (lblLibraryCount == null || lblLibraryCount.IsDisposed) return;
            if (!libraryCountClickBound)
            {
                libraryCountClickBound = true;
                lblLibraryCount.Click += delegate { if (libraryDuplicates.Count > 0) TidyLibraryDuplicates(); };
            }
            bool any = libraryDuplicates.Count > 0;
            if (any)
                lblLibraryCount.Text += string.Format(Lang.Text(" · {0} 组重复，点击整理", " · {0} duplicate group(s), click to tidy"), libraryDuplicates.Count);
            lblLibraryCount.ForeColor = any ? Theme.Accent : Theme.Dim;
            lblLibraryCount.Cursor = any ? Cursors.Hand : Cursors.Default;
            lblLibraryCount.AutoEllipsis = true;
        }

        // 每组选一张保留 其余删掉 不选就什么都不动
        private void TidyLibraryDuplicates()
        {
            foreach (List<GameProfile> group in new List<List<GameProfile>>(libraryDuplicates))
            {
                var options = new string[group.Count];
                for (int i = 0; i < group.Count; i++)
                    options[i] = group[i].Name + "  —  " + group[i].ExecutablePath;
                string body = string.Format(Lang.Text("这 {0} 张卡片在同一个安装目录，是同一个游戏。选一张保留，其余的会从游戏库删除，被删卡片的逐游戏设置不会保留。",
                    "These {0} cards share an install folder, so they are the same game. Pick one to keep; the others are removed from the library along with their per-game settings."), group.Count);
                int keep = PickOption(Lang.Text("整理重复的游戏", "Tidy duplicate games"), body, options, 0, Lang.Text("保留选中的", "Keep selected"), Lang.Text("先不整理", "Not now"));
                if (keep < 0) break;
                for (int i = 0; i < group.Count; i++)
                    if (i != keep) gameMode.RemoveProfile(group[i].Id);
            }
            RefreshGames();
        }
    }
}
