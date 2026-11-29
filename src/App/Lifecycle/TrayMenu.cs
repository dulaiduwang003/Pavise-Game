using System;
using System.ComponentModel;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class TrayMenu
    {
        private readonly GameMode gameMode;

        private readonly Action exitApp;

        private readonly Action afterChange;

        private readonly ContextMenuStrip strip;

        private readonly SynchronizationContext startupUi;
        private ToolStripMenuItem autostartItem;
        private int autostartRefreshing;
        private int autostartChanging;

#if PAVISE_SELFTEST
        internal Action<string> StartupTaskWarningForTest;
        internal Action<Action> StartupTaskWorkForTest;
        internal Action<Action> StartupTaskPostForTest;
#endif

        private static string reserve;

        private static int reserveScale;

        public ContextMenuStrip Strip
        {
            get
            {
                return strip;
            }
        }

        public TrayMenu(GameMode gameMode, Action exitApp, Action afterChange)
        {
            this.gameMode = gameMode;
            this.exitApp = exitApp;
            this.afterChange = afterChange;
            ToolStripManager.Renderer = new DarkMenuRenderer();
            strip = new ContextMenuStrip();
            startupUi = new WindowsFormsSynchronizationContext();
            StyleDropDown(strip);
            ContextMenuStrip contextMenuStrip = strip;
            CancelEventHandler value = delegate
            {
                Rebuild();
            };
            contextMenuStrip.Opening += value;
            Rebuild();
        }

        private void Changed()
        {
            Action action = afterChange;
            if (action != null)
            {
                try
                {
                    action();
                }
                catch
                {
                }
            }
        }

        private static void StyleDropDown(ToolStripDropDown dd)
        {
            dd.Font = Theme.UI(9.5f, false);
            ToolStripDropDownMenu toolStripDropDownMenu = dd as ToolStripDropDownMenu;
            if (toolStripDropDownMenu != null)
            {
                toolStripDropDownMenu.ShowImageMargin = true;
                toolStripDropDownMenu.ShowCheckMargin = false;
                toolStripDropDownMenu.ImageScalingSize = new Size(Theme.S(6), Theme.S(6));
            }
            dd.Opened += delegate
            {
                try
                {
                    Native.RoundCorners(dd.Handle);
                }
                catch
                {
                }
            };
        }

        private ToolStripMenuItem Item(string text, EventHandler onClick)
        {
            ToolStripMenuItem toolStripMenuItem = new ToolStripMenuItem(text);
            toolStripMenuItem.ForeColor = Theme.Fg;
            toolStripMenuItem.Padding = new Padding(0, Theme.S(7), 0, Theme.S(7));
            if (onClick != null)
            {
                toolStripMenuItem.Click += onClick;
            }
            return toolStripMenuItem;
        }

        private ToolStripMenuItem Check(string text, bool on, EventHandler onClick)
        {
            ToolStripMenuItem toolStripMenuItem = Item(text + Reserve(), onClick);
            toolStripMenuItem.Checked = on;
            return toolStripMenuItem;
        }

        private static string Reserve()
        {
            if (reserve == null || reserveScale != Theme.S(30))
            {
                reserveScale = Theme.S(30);
                Font font = Theme.UI(9.5f, false);
                int width = TextRenderer.MeasureText("\u00a0", font, Size.Empty, TextFormatFlags.NoPadding).Width;
                int wheelScale = ((width > 0) ? ((int)Math.Ceiling((double)Theme.S(30) / (double)width)) : 6);
                reserve = new string('\u00a0', Math.Max(7, wheelScale));
            }
            return reserve;
        }

        private void Rebuild()
        {
            while (strip.Items.Count > 0)
            {
                ToolStripItem toolStripItem = strip.Items[0];
                strip.Items.RemoveAt(0);
                toolStripItem.Dispose();
            }
            strip.Items.Add(Check(Lang.T("v14.master"), gameMode.Enabled, delegate
            {
                gameMode.Enabled = !gameMode.Enabled;
                Settings.Save("GameModeOn", gameMode.Enabled);
                Changed();
            }));
            autostartItem = Check(Lang.T("tm.autostart"), TaskHelper.IsStartupTaskEnabledCached(), delegate { ToggleAutostart(); });
            autostartItem.Enabled = Volatile.Read(ref autostartChanging) == 0 && TaskHelper.StartupTaskStateKnown;
            strip.Items.Add(autostartItem);
            strip.Items.Add(new ToolStripSeparator());
            strip.Items.Add(Item(Lang.T("tray.exit"), delegate
            {
                exitApp();
            }));
            RefreshAutostart();
        }

        private void QueueStartupTaskWork(Action work)
        {
#if PAVISE_SELFTEST
            if (StartupTaskWorkForTest != null) { StartupTaskWorkForTest(work); return; }
#endif
            if (!ThreadPool.QueueUserWorkItem(delegate { work(); }))
            {
                throw new InvalidOperationException("Startup task work could not be queued");
            }
        }

        private void PostStartupTaskResult(Action result)
        {
#if PAVISE_SELFTEST
            if (StartupTaskPostForTest != null) { StartupTaskPostForTest(result); return; }
#endif
            startupUi.Post(delegate { result(); }, null);
        }

        private void SyncAutostartItem()
        {
            if (strip.IsDisposed || strip.Disposing || autostartItem == null || autostartItem.IsDisposed) return;
            autostartItem.Checked = TaskHelper.IsStartupTaskEnabledCached();
            autostartItem.Enabled = Volatile.Read(ref autostartChanging) == 0 && TaskHelper.StartupTaskStateKnown;
        }

        private void RefreshAutostart()
        {
            if (Volatile.Read(ref autostartChanging) != 0 || Interlocked.CompareExchange(ref autostartRefreshing, 1, 0) != 0) return;
            try
            {
                QueueStartupTaskWork(delegate
                {
                    try
                    {
                        TaskHelper.IsStartupTaskEnabled();
                        PostStartupTaskResult(delegate
                        {
                            Interlocked.Exchange(ref autostartRefreshing, 0);
                            SyncAutostartItem();
                        });
                    }
                    catch { Interlocked.Exchange(ref autostartRefreshing, 0); }
                });
            }
            catch { Interlocked.Exchange(ref autostartRefreshing, 0); }
        }

        private void ToggleAutostart()
        {
            // 实际状态没查到前 菜单上的勾选只是默认值 用户看到的和后台取反的方向可能相反
            if (!TaskHelper.StartupTaskStateKnown) return;
            if (Interlocked.CompareExchange(ref autostartChanging, 1, 0) != 0) return;
            SyncAutostartItem();
            try
            {
                QueueStartupTaskWork(delegate
                {
                    string failure;
                    TaskHelper.UpdateStartupTaskFromUi(null, TaskHelper.IsStartupTaskEnabled,
                        enabled => enabled ? TaskHelper.CreateStartupTask() : TaskHelper.DeleteStartupTask(), out failure);
                    try { PostStartupTaskResult(delegate { CompleteAutostartChange(failure); }); }
                    catch { Interlocked.Exchange(ref autostartChanging, 0); }
                });
            }
            catch (Exception error) { CompleteAutostartChange(error.Message); }
        }

        private void CompleteAutostartChange(string failure)
        {
            Interlocked.Exchange(ref autostartChanging, 0);
            if (strip.IsDisposed || strip.Disposing) return;
            SyncAutostartItem();
            if (failure != null)
            {
                string body = Lang.T("msg.taskfail") + (string.IsNullOrEmpty(failure) ? "" : ("\r\n\r\n" + failure));
#if PAVISE_SELFTEST
                if (StartupTaskWarningForTest == null)
                    throw new InvalidOperationException("Startup task warning was not mocked");
                StartupTaskWarningForTest(body);
#else
                PaviseDialog.Warn(null, "PAVISE AUTO", body);
#endif
            }
            Changed();
        }
    }
}
