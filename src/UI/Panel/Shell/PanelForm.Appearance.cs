using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace PaviseApp
{
    internal partial class PanelForm : Form
    {
        private void SetToolbarVisible(bool visible)
        {
            lblAuditStatus.Visible = visible;
            btnAuditRun.Visible = visible;
            btnAuditFixAll.Visible = visible;
            btnAuditCancel.Visible = false;
            if (visible)
            {
                UpdateFixAllState();
            }
        }
        private static bool SameRgb(Color a, Color b)
        {
            if (a.R == b.R && a.G == b.G)
            {
                return a.B == b.B;
            }
            return false;
        }
        private static void ApplyBackdropLabels(Control host)
        {
            if (!Backdrop.AppliesTo(host))
            {
                return;
            }
            foreach (Control control in host.Controls)
            {
                Label label = control as Label;
                if (label != null && label.BackColor != Color.Transparent)
                {
                    label.BackColor = Color.Transparent;
                }
                if (control.HasChildren)
                {
                    ApplyBackdropLabels(control);
                }
            }
        }
        public void SetRuntimeIcon(Icon value)
        {
            if (value == null)
            {
                return;
            }
            if (base.InvokeRequired)
            {
                Icon copy = (Icon)value.Clone();
                BeginInvoke((MethodInvoker)delegate
                {
                    using (copy)
                    {
                        SetRuntimeIcon(copy);
                    }
                });
                return;
            }
            Icon icon = (Icon)value.Clone();
            Icon icon2 = appIcon;
            appIcon = icon;
            base.Icon = icon;
            if (icon2 != null)
            {
                icon2.Dispose();
            }
        }
        private void ApplyPendingDpiRebuild()
        {
            if (base.IsDisposed || base.Disposing || runtimeShutdownBusy) return;
            if (!Dpi.UpdateWindow(base.Handle)) return;
            Logger.Log(() => Lang.T("log.panelform.11") + Dpi.WindowDpi(base.Handle));
            RebuildUiForScale();
        }

        private void RebuildUiForScale()
        {
            if (base.IsDisposed || base.Disposing || runtimeShutdownBusy) return;
            Rectangle area = Screen.FromHandle(base.Handle).WorkingArea;
            Theme.DropFontCache();
            RebuildUi();
            if (!Dpi.NoFit && base.WindowState == FormWindowState.Normal)
            {
                // 放大后仍留在选择比例时的屏幕内 避免右侧或底部控件越界
                int left = Math.Max(area.Left, Math.Min(base.Left, area.Right - base.Width));
                int top = Math.Max(area.Top, Math.Min(base.Top, area.Bottom - base.Height));
                base.Location = new Point(left, top);
            }
        }

        private bool windowScaleUpdatePending;

        private void QueueWindowScaleUpdate()
        {
            if (shotMode || Dpi.NoFit || windowScaleUpdatePending || base.IsDisposed || base.Disposing || runtimeShutdownBusy || !base.IsHandleCreated || !base.Visible || moveSizeLoop) return;
            windowScaleUpdatePending = true;
            BeginInvoke((MethodInvoker)delegate
            {
                windowScaleUpdatePending = false;
                if (shotMode || Dpi.NoFit || base.IsDisposed || base.Disposing || runtimeShutdownBusy || !base.IsHandleCreated || !base.Visible || moveSizeLoop || base.WindowState == FormWindowState.Minimized) return;
                // 普通调整窗口大小仍由客户区适配处理 仅环境变化时恢复所选比例
                if (Dpi.UpdateWindowEnvironment(base.Handle)) ApplyPendingDpiRebuild();
            });
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            QueueWindowScaleUpdate();
        }
        private static void CollectThemeControls(Control parent, List<Control> controls)
        {
            controls.Add(parent);
            foreach (Control control in parent.Controls)
            {
                CollectThemeControls(control, controls);
            }
        }
        private void ApplyUiPalette(UiPalette previous)
        {
            UiPalette next = new UiPalette();
            List<Control> list = new List<Control>();
            CollectThemeControls(this, list);
            if (libraryConfigurationDialog != null && !libraryConfigurationDialog.IsDisposed)
            {
                CollectThemeControls(libraryConfigurationDialog, list);
            }
            foreach (Control item in list)
            {
                item.SuspendLayout();
            }
            try
            {
                for (int listIndex = list.Count - 1; listIndex >= 0; listIndex--)
                {
                    Control control = list[listIndex];
                    Color color = previous.Remap(control.BackColor, next);
                    Color color2 = previous.Remap(control.ForeColor, next);
                    if (control.BackColor != color)
                    {
                        control.BackColor = color;
                    }
                    if (control.ForeColor != color2)
                    {
                        control.ForeColor = color2;
                    }
                    FxControl fxControl = control as FxControl;
                    if (fxControl != null)
                    {
                        fxControl.Bg = previous.Remap(fxControl.Bg, next);
                    }
                    RoundPanel roundPanel = control as RoundPanel;
                    if (roundPanel != null)
                    {
                        roundPanel.Fill = previous.Remap(roundPanel.Fill, next);
                        roundPanel.Border = previous.Remap(roundPanel.Border, next);
                    }
                    SettingCard settingCard = control as SettingCard;
                    if (settingCard != null)
                    {
                        settingCard.ValueColor = previous.Remap(settingCard.ValueColor, next);
                        settingCard.SetStatus(settingCard.StatusText, previous.Remap(settingCard.StatusColor, next));
                    }
                    FamilySuppressionSwitch familySuppressionSwitch = control as FamilySuppressionSwitch;
                    if (familySuppressionSwitch != null)
                    {
                        familySuppressionSwitch.Surface = previous.Remap(familySuppressionSwitch.Surface, next);
                    }
                    GameCardExtension gameCardExtension = control as GameCardExtension;
                    if (gameCardExtension != null)
                    {
                        gameCardExtension.SetSurface(Theme.Card);
                    }
                    ModuleBanner moduleBanner = control as ModuleBanner;
                    if (moduleBanner != null)
                    {
                        moduleBanner.StateColor = previous.Remap(moduleBanner.StateColor, next);
                    }
                    StatusDot statusDot = control as StatusDot;
                    if (statusDot != null)
                    {
                        statusDot.Color = previous.Remap(statusDot.Color, next);
                    }
                    CoreMatrix coreMatrix = control as CoreMatrix;
                    if (coreMatrix != null)
                    {
                        coreMatrix.SelectionColor = previous.Remap(coreMatrix.SelectionColor, next);
                    }
                    LinkLabel linkLabel = control as LinkLabel;
                    if (linkLabel != null)
                    {
                        linkLabel.LinkColor = previous.Remap(linkLabel.LinkColor, next);
                        linkLabel.ActiveLinkColor = previous.Remap(linkLabel.ActiveLinkColor, next);
                        linkLabel.VisitedLinkColor = previous.Remap(linkLabel.VisitedLinkColor, next);
                    }
                    if (control.ContextMenuStrip != null)
                    {
                        RefreshMenuPalette(control.ContextMenuStrip, previous, next);
                    }
                    if (control is ScrollableControl || control is TextBoxBase || control is ListControl)
                    {
                        Native.RefreshDark(control);
                    }
                }
                if (themeSwitch != null)
                {
                    themeSwitch.SetSilently(Theme.LightMode);
                }
                for (int i = 0; i < modeSwatches.Length; i++)
                {
                    foreach (ColorSwatch item2 in modeSwatches[i])
                    {
                        if (item2.IsDefault)
                        {
                            item2.Swatch = Theme.ModeColorBuiltin((PerformancePreset)i);
                            item2.Invalidate();
                        }
                    }
                }
                RefreshAccentLabels();
                RefreshModeAccentLabels();
                if (pageSettings == curPage && settingsTabs.Index == AboutTab)
                {
                    RefreshAboutIcon();
                }
            }
            finally
            {
                for (int listIndex2 = list.Count - 1; listIndex2 >= 0; listIndex2--)
                {
                    list[listIndex2].ResumeLayout(false);
                }
            }
            InvalidateVisibleTheme();
            if (libraryConfigurationDialog != null && !libraryConfigurationDialog.IsDisposed)
            {
                libraryConfigurationDialog.Invalidate(true);
            }
        }
        private void InvalidateVisibleTheme()
        {
            Invalidate(false);
            if (root == null || root.IsDisposed)
            {
                return;
            }
            root.Invalidate(false);
            foreach (Control control in root.Controls)
            {
                if (control.Visible)
                {
                    control.Invalidate(true);
                }
            }
        }
        private void StepIntro()
        {
            if (introActive)
            {
                if (introMotion.Step())
                {
                    base.Opacity = 1.0 - (double)introMotion.Value;
                }
                else
                {
                    FinishIntro();
                }
            }
        }
        private void FinishIntro()
        {
            introActive = false;
            if (base.Opacity < 1.0)
            {
                base.Opacity = 1.0;
            }
            DropLayeredStyle();
            QueueUnseenReleaseNotes();
        }
        private void DropLayeredStyle()
        {
            if (!base.AllowTransparency)
            {
                return;
            }
            try
            {
                base.Opacity = 1.0;
                base.AllowTransparency = false;
                Invalidate(true);
            }
            catch
            {
            }
        }
        private void BeginIntro()
        {
            StopPageReveal();
            introActive = false;
            introPending = true;
            base.Opacity = 0.0;
        }
        internal static AutoHideAction NextAutoHide(bool gameActive, ref bool lastActive, ref bool armed, bool settingOn, bool visible)
        {
            if (gameActive == lastActive)
            {
                return AutoHideAction.None;
            }
            lastActive = gameActive;
            if (!gameActive)
            {
                armed = false;
                return AutoHideAction.Cancel;
            }
            if (armed)
            {
                return AutoHideAction.None;
            }
            armed = true;
            if (!settingOn || !visible)
            {
                return AutoHideAction.None;
            }
            return AutoHideAction.Schedule;
        }
        private void BeginOutro()
        {
            if (SelfUpdateGate.IsBusy) { UpdateDialog.ActivateCurrent(); return; }
            StopPageReveal();
            if (outroActive)
            {
                return;
            }
            if (!base.IsHandleCreated || base.IsDisposed || !base.Visible || base.WindowState != 0)
            {
                Hide();
                return;
            }
            if (introActive)
            {
                FinishIntro();
            }
            introPending = false;
            outroActive = true;
            base.AllowTransparency = true;
            base.Opacity = 1.0;
            outroWatch.Reset();
            outroWatch.Start();
            if (outroTimer == null)
            {
                outroTimer = new System.Windows.Forms.Timer();
                outroTimer.Interval = 10;
                outroTimer.Tick += OnOutroTick;
            }
            outroTimer.Start();
        }
        private void FinishOutro(bool hide)
        {
            outroActive = false;
            outroWatch.Reset();
            if (outroTimer != null)
            {
                outroTimer.Stop();
            }
            if (!base.IsDisposed)
            {
                if (hide)
                {
                    Hide();
                }
                base.Opacity = 1.0;
                DropLayeredStyle();
            }
        }
        private void CancelOutro()
        {
            if (outroActive)
            {
                FinishOutro(false);
            }
        }
        private void CancelAutoHide()
        {
            if (autoHideTimer != null)
            {
                autoHideTimer.Stop();
                autoHideTimer.Tick -= OnAutoHideTick;
                autoHideTimer.Dispose();
                autoHideTimer = null;
            }
        }
    }
}
