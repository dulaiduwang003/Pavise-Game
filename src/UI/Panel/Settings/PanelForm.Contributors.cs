using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PaviseApp
{
    internal partial class PanelForm
    {
        private const int AppearanceTab = 1, AiTab = 2, ContributorsTab = 3, AboutTab = 4, EasterTab = 5;
        // 彩蛋页默认藏着 关于页里快速连点三次作者邮箱才出现 本次运行内一直留着
        private bool easterRevealed;
        private int easterClicks;
        private long easterLastClick;
        private Label contributorsTitle, contributorsHint, contributorsJoin;
        private ContributorWall contributorWall;

        private DBPanel BuildContributorsPage()
        {
            var panel = new DBPanel { Visible = false };
            contributorsTitle = ContributorsLabel(PerformancePolicy.Text("致谢", "Acknowledgements"), 12f, true, Theme.Fg);
            contributorsTitle.Name = "ContributorsTitle";
            contributorsHint = ContributorsLabel(PerformancePolicy.Text("感谢以下开发者对 Pavise 的贡献", "We thank the following developers for their contributions to Pavise"), 9f, false, Theme.Dim);
            contributorsHint.Name = "ContributorsHint";
            contributorWall = new ContributorWall { Name = "ContributorWall", BackColor = Theme.Card };
            contributorWall.OpenRequested = OpenExternal;
            contributorsJoin = ContributorsLabel(PerformancePolicy.Text("在 GitHub 参与贡献 →", "Contribute on GitHub →"), 9.5f, true, Theme.Accent);
            contributorsJoin.Name = "ContributorsJoin";
            contributorsJoin.Cursor = Cursors.Hand;
            contributorsJoin.Click += delegate { OpenExternal(App.RepoUrl); };
            panel.Controls.AddRange(new Control[] { contributorsTitle, contributorsHint, contributorWall, contributorsJoin });
            contributorWall.SetPeople(ContributorsFeed.Load());
            return panel;
        }

        private static Label ContributorsLabel(string text, float size, bool bold, Color color)
        {
            return new Label
            {
                Text = text,
                Font = Theme.UI(size, bold),
                ForeColor = color,
                BackColor = Color.Transparent,
                UseMnemonic = false,
                AutoSize = false
            };
        }

        // 切到这一页时先显示本地名单 再去官网取一次 取到后刷新
        private void ShowContributors()
        {
            if (contributorWall == null || contributorWall.IsDisposed) return;
            contributorWall.SetPeople(ContributorsFeed.Load());
            LayoutSettingsWorkspace();
            ContributorsFeed.RefreshAsync(delegate(List<Contributor> people)
            {
                try
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    BeginInvoke((MethodInvoker)delegate
                    {
                        // 名单没变时只换头像 不重新排版 页面不会跳
                        if (contributorWall == null || contributorWall.IsDisposed) return;
                        if (contributorWall.SetPeople(people)) LayoutSettingsWorkspace();
                    });
                }
                catch (InvalidOperationException) { }
            });
        }

        private void LayoutContributors(DBPanel panel)
        {
            if (panel == null || contributorWall == null || contributorWall.IsDisposed) return;
            Point scroll = new Point(0, -panel.AutoScrollPosition.Y);
            panel.AutoScrollPosition = Point.Empty;
            int left = Theme.S(20), top = Theme.S(18);
            int width = Math.Max(Theme.S(200), panel.ClientSize.Width - left * 2);
            int y = top;
            foreach (Label label in new[] { contributorsTitle, contributorsHint })
            {
                int height = TextRenderer.MeasureText(label.Text, label.Font, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                label.SetBounds(left, y, width, height);
                y += height + Theme.S(6);
            }
            y += Theme.S(10);
            contributorWall.Width = width;
            int wallHeight = contributorWall.PreferredHeightFor(width);
            contributorWall.SetBounds(left, y, width, wallHeight);
            y += wallHeight + Theme.S(18);
            int joinHeight = TextRenderer.MeasureText(contributorsJoin.Text, contributorsJoin.Font).Height + Theme.S(4);
            contributorsJoin.SetBounds(left, y, width, joinHeight);
            y += joinHeight + Theme.S(16);
            panel.AutoScrollMinSize = new Size(0, y);
            panel.AutoScrollPosition = scroll;
        }

        // 找到彩蛋 亮出彩蛋页并跳过去
        private void RevealEasterEgg()
        {
            if (settingsWorkspaceTabs == null || settingsWorkspaceTabs.Count <= EasterTab || settingsTabs == null) return;
            easterRevealed = true;
            settingsWorkspaceTabs[EasterTab].Visible = true;
            settingsTabs.Index = EasterTab;
            LayoutSettingsWorkspace();
        }
    }
}
