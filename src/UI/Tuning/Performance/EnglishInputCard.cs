using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class EnglishInputCard : PerformanceFeatureCard
    {
        private static readonly WindowsGameInputLanguageApi KeyboardApi = new WindowsGameInputLanguageApi();
        private static int addingLayout;

        private readonly GameMode mode;
        private readonly Toggle inputToggle;
        private readonly LinkLabel layoutAction;
        private readonly Func<bool?> hasLayout;
        private readonly Func<bool> addLayout;
        private bool addPending;
        private bool showLayoutAction;
        private bool openSettings;
        private bool? addAccepted;

        protected override bool AlwaysShowStatus { get { return true; } }
        protected override LinkLabel StatusAction { get { return layoutAction; } }
        protected override bool ShowStatusAction { get { return showLayoutAction; } }

        internal EnglishInputCard(GameMode mode, Action saveFailed, Func<bool?> hasLayout = null, Func<bool> addLayout = null)
        {
            this.mode = mode;
#if PAVISE_SELFTEST
            this.hasLayout = hasLayout ?? (() => true);
#else
            this.hasLayout = hasLayout ?? KeyboardApi.HasUsEnglishLayout;
#endif
            this.addLayout = addLayout ?? KeyboardApi.TryAddUsEnglishLayout;
            Name = "EnglishInputCard";
            Title = Lang.T("englishinput.title");
            Desc = Lang.T("englishinput.detail");
            CompactRow = true;

            inputToggle = PanelForm.MakeSwitch(mode.EnglishInputEnabled, null);
            inputToggle.Name = "manualPerformance_" + GameMode.EnglishInputPreferenceKey;
            inputToggle.AccessibleName = Title;
            inputToggle.AccessibleDescription = Desc;
            inputToggle.CheckedChanged += delegate
            {
                bool saved = mode.TrySetEnglishInputEnabled(inputToggle.Checked);
                inputToggle.SetSilently(mode.EnglishInputEnabled);
                if (!saved) saveFailed();
            };
            Host(inputToggle);

            layoutAction = new LinkLabel
            {
                Name = "EnglishInputLayoutAction",
                AccessibleRole = AccessibleRole.Link,
                BackColor = Color.Transparent,
                UseMnemonic = false,
                LinkBehavior = LinkBehavior.AlwaysUnderline,
                TabIndex = 2,
                Visible = false
            };
            layoutAction.LinkClicked += AddOrOpenSettings;
            Controls.Add(layoutAction);
            TrackChildHover(layoutAction);
            RefreshOptions();
        }

        internal void RefreshOptions()
        {
            inputToggle.SetSilently(mode.EnglishInputEnabled);
            bool? loaded = hasLayout();
            bool busy = addPending || Volatile.Read(ref addingLayout) != 0;
            showLayoutAction = loaded != true && !busy;
            openSettings = !loaded.HasValue || addAccepted.HasValue;
            layoutAction.Text = layoutAction.AccessibleName = Lang.T(openSettings ? "englishinput.layout.settings" : "englishinput.layout.add");
            layoutAction.Visible = showLayoutAction;
            layoutAction.LinkColor = layoutAction.VisitedLinkColor = Theme.Accent;
            layoutAction.ActiveLinkColor = Theme.Fg;

            string status = "";
            if (busy) status = Lang.T("englishinput.layout.adding");
            else if (loaded == true && addAccepted.HasValue) status = Lang.T("englishinput.layout.ready");
            else if (loaded != true)
            {
                if (addAccepted.HasValue)
                    status = Lang.T(addAccepted.Value ? "englishinput.layout.pending" : "englishinput.layout.failed");
                else
                    status = Lang.T(loaded.HasValue ? "englishinput.layout.missing" : "englishinput.layout.unavailable");
            }
            SetStatus(status, showLayoutAction ? Theme.Warning : Theme.Dim);
            ArrangePresentation();
        }

        private async void AddOrOpenSettings(object sender, LinkLabelLinkClickedEventArgs args)
        {
            RefreshOptions();
            if (!showLayoutAction) return;
            if (openSettings)
            {
                try
                {
                    using (Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true })) { }
                }
                catch (Exception)
                {
                    PaviseDialog.Warn(FindForm(), Title, Lang.T("englishinput.layout.settingsfailed"));
                }
                return;
            }

            if (Interlocked.CompareExchange(ref addingLayout, 1, 0) != 0) return;
            bool accepted = false;
            addPending = true;
            try
            {
                RefreshOptions();
                accepted = await Task.Run(addLayout).ConfigureAwait(false);
            }
            catch (Exception error)
            {
                Logger.Info(() => Logger.Format("添加美式键盘失败：{0}", "Could not add the US keyboard: {0}", error.GetType().Name));
            }
            finally
            {
                Interlocked.Exchange(ref addingLayout, 0);
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (Disposing || IsDisposed) return;
                        addPending = false;
                        addAccepted = accepted;
                        RefreshOptions();
                    });
                }
                catch (InvalidOperationException) { }
            }
        }
    }
}
