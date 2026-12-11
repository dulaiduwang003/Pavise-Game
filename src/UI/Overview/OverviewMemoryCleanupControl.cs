using System;
using System.Drawing;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class OverviewMemoryCleanupControl : Control
    {
        internal readonly MemoryCleanupButton CleanButton;

        private string status;
        private bool sessionActive;
        private bool paviseMemoryStep;
        internal void SetGamePolicy(bool active)
        {
            if (sessionActive == active) return;
            sessionActive = active;
            CleanButton.AccessibleDescription = active ? ManualMemoryText.GameHint : ManualMemoryText.Hint;
            if (CleanButton.Busy)
            {
                if (paviseMemoryStep) ShowProgress(1, ManualMemoryStep.PaviseMemory);
                return;
            }
            CleanButton.Text = active ? ManualMemoryText.GameButton : ManualMemoryText.Button;
            SetStatus(active ? ManualMemoryText.GameHint : ManualMemoryText.Hint);
        }

        internal Rectangle StatusBounds;

        internal string StatusText
        {
            get
            {
                return status;
            }
        }

        internal event EventHandler GeometryChanged;

        internal event EventHandler CleanRequested;

        internal OverviewMemoryCleanupControl(bool elevated)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            base.Tag = "workspace-canvas";
            BackColor = Theme.Bg;
            base.TabStop = false;
            CleanButton = new MemoryCleanupButton
            {
                Name = "overviewManualMemoryClean",
                Tag = "workspace-canvas",
                AccessibleName = ManualMemoryText.Title,
                AccessibleDescription = ManualMemoryText.Hint,
                Enabled = elevated
            };
            MemoryCleanupButton cleanButton = CleanButton;
            EventHandler value = delegate
            {
                if (this.CleanRequested != null)
                {
                    this.CleanRequested(this, EventArgs.Empty);
                }
            };
            cleanButton.Click += value;
            base.Controls.Add(CleanButton);
            SetStatus(elevated ? ManualMemoryText.Hint : ManualMemoryText.Permission);
        }

        internal int MeasureHeight(int width)
        {
            int textHeightResult = OverviewHudDrawing.TextHeight(status, Theme.UI(8f, false), Math.Max(1, width - Theme.S(2)));
            return Theme.S(40) + textHeightResult;
        }

        private void SetStatus(string value)
        {
            int measureHeightResult = MeasureHeight(base.Width);
            status = value ?? "";
            base.AccessibleDescription = status;
            Arrange();
            Invalidate();
            if (measureHeightResult != MeasureHeight(base.Width) && this.GeometryChanged != null)
            {
                this.GeometryChanged(this, EventArgs.Empty);
            }
        }

        private void Arrange()
        {
            CleanButton.SetBounds(0, 0, Math.Max(1, base.Width - Theme.S(2)), Theme.S(32));
            StatusBounds = new Rectangle(0, Theme.S(38), Math.Max(1, base.Width - Theme.S(2)), OverviewHudDrawing.TextHeight(status, Theme.UI(8f, false), Math.Max(1, base.Width - Theme.S(2))));
        }

        internal void ShowProgress(int number, ManualMemoryStep step)
        {
            CleanButton.Busy = true;
            paviseMemoryStep = step == ManualMemoryStep.PaviseMemory;
            CleanButton.Text = ManualMemoryText.T("清理中…", "Cleaning…", "解放中…");
            string stage = paviseMemoryStep && sessionActive ? ManualMemoryText.GameHint : ManualMemoryText.Stage(step);
            SetStatus(number + "/" + (paviseMemoryStep ? 1 : ManualMemoryCleaner.OrderedSteps.Length) + " " + stage);
        }

        internal void ShowReport(ManualMemoryReport report)
        {
            CleanButton.Busy = false;
            CleanButton.Text = sessionActive ? ManualMemoryText.GameButton : ManualMemoryText.Button;
            SetStatus(ManualMemoryText.Summary(report));
        }

        internal void ShowError(string message)
        {
            CleanButton.Busy = false;
            CleanButton.Text = sessionActive ? ManualMemoryText.GameButton : ManualMemoryText.Button;
            SetStatus(message);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if (CleanButton != null)
            {
                Arrange();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            WorkspaceCanvasSurface.Paint(e.Graphics, this, e.ClipRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            OverviewHudDrawing.Text(e.Graphics, status, Theme.UI(8f, false), StatusBounds, Theme.Dim);
        }
    }
}
