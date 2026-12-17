using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PaviseApp
{
    internal sealed class SystemEnhancementDialog : Form
    {
        private sealed class Row
        {
            internal Toggle Switch;
            internal Label Status;
            internal string Description;
            internal PerformanceTuning.SystemEnhancementObservation Observation;
            internal bool Pending;
            internal bool Target;
            internal bool SubmissionFailed;
        }

        private readonly Dictionary<SystemEnhancementPart, Row> rows = new Dictionary<SystemEnhancementPart, Row>();
        private readonly Func<SystemEnhancementPart, bool, Action<bool, PerformanceTuning.SystemEnhancementObservation[]>, bool> submit;
        private readonly bool editable;
        private readonly int footerTop;

        internal SystemEnhancementDialog(Rectangle workingArea, bool editable,
            PerformanceTuning.SystemEnhancementObservation[] initial,
            Func<SystemEnhancementPart, bool, Action<bool, PerformanceTuning.SystemEnhancementObservation[]>, bool> submit)
        {
            this.editable = editable;
            this.submit = submit;
            Name = "SystemEnhancementDialog";
            Text = Lang.T("env.enhance.title");
            AccessibleName = Text;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = MaximizeBox = false;
            DoubleBuffered = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.Fg;

            int padding = Theme.S(26);
            int available = workingArea.Width - Theme.S(30);
            // 屏幕够宽就左右两栏 左栏 VBS CPU 音频 右栏多媒体调度 窄屏退回单栏滚动
            bool split = available >= Theme.S(980);
            int width = Math.Min(split ? Theme.S(1080) : Theme.S(720), available);
            int contentWidth = width - 2 * padding;
            var heading = TextLabel(Text, 15f, true, Theme.Fg);
            heading.SetBounds(padding, Theme.S(22), contentWidth, Measure(heading, contentWidth));

            var body = new DBPanel { Name = "SystemEnhancementRows", AutoScroll = true, BackColor = Theme.Bg };
            int usable = contentWidth - SystemInformation.VerticalScrollBarWidth - Theme.S(4);
            int columnGap = split ? Theme.S(36) : 0;
            int columnWidth = split ? (usable - columnGap) / 2 : usable;
            int rightX = split ? columnWidth + columnGap : 0;
            int y = 0;
            AddGroup(body, "vbs", 0, columnWidth, ref y, SystemEnhancementPart.MemoryIntegrity,
                SystemEnhancementPart.VirtualizationSecurity, SystemEnhancementPart.Hypervisor);
            AddGroup(body, "cpu", 0, columnWidth, ref y, SystemEnhancementPart.CpuBasic, SystemEnhancementPart.CpuExpanded);
            AddGroup(body, "audio", 0, columnWidth, ref y, SystemEnhancementPart.AudioIdle);
            int rightY = split ? 0 : y;
            AddGroup(body, "multimedia", rightX, columnWidth, ref rightY, SystemEnhancementPart.NetworkThrottling,
                SystemEnhancementPart.BackgroundCpuReserve, SystemEnhancementPart.GamesScheduling,
                SystemEnhancementPart.GamesGpuPriority, SystemEnhancementPart.GamesIoPriority);
            AddGroup(body, "kernel", rightX, columnWidth, ref rightY, SystemEnhancementPart.KernelAutologgers);
            y = Math.Max(y, rightY);
            if (split)
            {
                var divider = new Panel { Name = "SystemEnhancementColumnDivider", BackColor = Theme.Stroke, TabStop = false };
                divider.SetBounds(columnWidth + columnGap / 2, 0, 1, y - Theme.S(8));
                body.Controls.Add(divider);
            }
            body.AutoScrollMinSize = new Size(0, y);

            var note = TextLabel(Lang.T("env.enhance.reboot.note"), 9f, false, Theme.Dim);
            note.Name = "SystemEnhancementRestartNote";
            int noteHeight = Measure(note, contentWidth);
            var admin = TextLabel(Lang.T("env.performance.needadmin"), 9f, false, Theme.Warning);
            int adminHeight = editable ? 0 : Measure(admin, contentWidth) + Theme.S(8);
            int buttonHeight = Theme.S(34);
            int bodyTop = heading.Bottom + Theme.S(16);
            int footerHeight = Theme.S(62) + noteHeight + adminHeight + buttonHeight;
            int maxHeight = Math.Min(workingArea.Height - Theme.S(30), Theme.S(940));
            int bodyHeight = Math.Min(y, Math.Max(Theme.S(60), maxHeight - bodyTop - footerHeight));
            body.SetBounds(padding, bodyTop, contentWidth, bodyHeight);
            footerTop = body.Bottom + Theme.S(10);
            note.SetBounds(padding, footerTop + Theme.S(12), contentWidth, noteHeight);
            admin.SetBounds(padding, note.Bottom + Theme.S(8), contentWidth, Math.Max(0, adminHeight - Theme.S(8)));

            var close = new LibraryDialogButton(Lang.T("env.enhance.close"), true)
            {
                Name = "SystemEnhancementClose",
                TabIndex = 1,
                DialogResult = DialogResult.OK
            };
            close.SetBounds(width - padding - Theme.S(108), note.Bottom + adminHeight + Theme.S(14), Theme.S(108), buttonHeight);
            ClientSize = new Size(width, close.Bottom + Theme.S(20));
            Controls.AddRange(new Control[] { heading, body, note, close });
            if (editable) admin.Dispose();
            else Controls.Add(admin);
            CancelButton = close;
            ActiveControl = close;
            ApplySnapshot(initial);
        }

        private void AddGroup(Control body, string group, int x, int width, ref int y, params SystemEnhancementPart[] parts)
        {
            var caption = TextLabel(Lang.T("env.enhance.group." + group), 10f, true, Theme.Accent);
            caption.Name = "SystemEnhancementGroup" + group;
            caption.SetBounds(x, y, width, Measure(caption, width));
            body.Controls.Add(caption);
            y = caption.Bottom + Theme.S(4);
            foreach (SystemEnhancementPart part in parts)
            {
                AddRow(body, part, x, width, ref y);
            }
            y += Theme.S(8);
        }

        private void AddRow(Control body, SystemEnhancementPart part, int x, int width, ref int y)
        {
            string name = part.ToString();
            string key = Lang.SystemEnhancementKey(name);
            string description = Lang.T(key + ".description");
            var title = TextLabel(Lang.T(key + ".title"), 9.25f, true, Theme.Fg);
            var detail = TextLabel(description, 8.5f, false, Theme.Dim);
            var status = TextLabel("", 8.5f, false, Theme.Dim);
            status.Name = "SystemEnhancementStatus" + name;
            status.TextAlign = ContentAlignment.MiddleRight;
            var toggle = new Toggle
            {
                Name = "SystemEnhancement" + name,
                AccessibleName = title.Text,
                Bg = Theme.Bg,
                Size = new Size(Theme.S(46), Theme.S(24)),
                TabIndex = rows.Count
            };
            var line = new Panel { BackColor = Theme.Stroke, TabStop = false };
            int gap = Theme.S(12);
            int statusWidth = Math.Min(Theme.S(150), width / 3);
            int textWidth = width - 2 * gap - statusWidth - toggle.Width;
            int titleHeight = Measure(title, textWidth);
            int detailHeight = Measure(detail, textWidth);
            int rowHeight = Math.Max(Theme.S(48), titleHeight + detailHeight + Theme.S(12));
            title.SetBounds(x, y + Theme.S(4), textWidth, titleHeight);
            detail.SetBounds(x, title.Bottom + Theme.S(2), textWidth, detailHeight);
            status.SetBounds(x + textWidth + gap, y + Theme.S(2), statusWidth, rowHeight - Theme.S(4));
            toggle.Location = new Point(x + width - toggle.Width, y + (rowHeight - toggle.Height) / 2);
            line.SetBounds(x, y + rowHeight, width, 1);
            body.Controls.AddRange(new Control[] { title, detail, status, toggle, line });
            rows.Add(part, new Row { Switch = toggle, Status = status, Description = description });
            toggle.CheckedChanged += delegate { Change(part, toggle.Checked); };
            // 没应用上时点状态文字重试 开关照常能关
            status.Click += delegate { if (toggle.Enabled && CanRetry(rows[part])) Change(part, true); };
            y = line.Bottom + Theme.S(2);
        }

        // 外部刷新来的新状态说明后台已经结束 之前提交被拒留下的失败标记不再适用
        internal void ApplySnapshot(PerformanceTuning.SystemEnhancementObservation[] snapshot)
        {
            ApplySnapshot(snapshot, true);
        }

        private void ApplySnapshot(PerformanceTuning.SystemEnhancementObservation[] snapshot, bool clearRejected)
        {
            if (snapshot != null)
            {
                foreach (KeyValuePair<SystemEnhancementPart, Row> row in rows)
                {
                    row.Value.Observation = snapshot[(int)row.Key];
                    if (clearRejected && !row.Value.Pending) row.Value.SubmissionFailed = false;
                }
            }
            RefreshRows();
        }

        private void Change(SystemEnhancementPart part, bool value)
        {
            Row row = rows[part];
            if (!row.Switch.Enabled)
            {
                RefreshRows();
                return;
            }
            row.Target = value;
            row.Pending = true;
            row.SubmissionFailed = false;
            RefreshRows();
            if (submit(part, value, delegate(bool succeeded, PerformanceTuning.SystemEnhancementObservation[] snapshot)
            {
                if (IsDisposed) return;
                row.Pending = false;
                var outcome = snapshot == null ? null : snapshot[(int)part];
                row.SubmissionFailed = !succeeded && (outcome == null ||
                    (outcome.Requested != value && !IsFailure(outcome.State)
                        && outcome.State != "unsupported" && outcome.State != "unverified"));
                ApplySnapshot(snapshot, false);
            }))
            {
                return;
            }
            row.Pending = false;
            row.SubmissionFailed = true;
            RefreshRows();
        }

        private void RefreshRows()
        {
            bool cpuBusy = rows[SystemEnhancementPart.CpuBasic].Pending || rows[SystemEnhancementPart.CpuExpanded].Pending;
            foreach (KeyValuePair<SystemEnhancementPart, Row> entry in rows)
            {
                Row row = entry.Value;
                var observation = row.Observation;
                bool isCpu = entry.Key == SystemEnhancementPart.CpuBasic || entry.Key == SystemEnhancementPart.CpuExpanded;
                bool selected = row.Pending ? row.Target : observation != null && observation.Requested;
                string state = row.Pending ? (row.Target ? "working" : "restoring")
                    : row.SubmissionFailed ? "failed" : observation == null ? null
                    : CanRetry(row) ? "retry" : observation.State;
                string key = "env.enhance.state." + state;
                string status = state == null ? Lang.T("env.enhance.loading") : Lang.T(key);
                if (status == key) status = PerformanceTuning.Label(state);
                row.Switch.SetSilently(selected);
                row.Switch.Enabled = editable && observation != null && observation.Supported
                    && !observation.Busy && !row.Pending && !(isCpu && cpuBusy);
                row.Status.Text = status;
                row.Status.Cursor = state == "retry" && row.Switch.Enabled ? Cursors.Hand : Cursors.Default;
                row.Status.ForeColor = IsFailure(state) || state == "retry" || PerformanceTuning.EnhancementBlocked(state) || state == "pending-reboot" || state == "restore-pending-reboot"
                    ? Theme.Warning : selected ? Theme.Accent : Theme.Dim;
                row.Switch.AccessibleDescription = row.Description + " " + status;
            }
        }

        private static bool CanRetry(Row row)
        {
            return !row.Pending && !row.SubmissionFailed && row.Observation != null && row.Observation.Requested
                && (row.Observation.State == "failed" || row.Observation.State == "stopped");
        }

        private static bool IsFailure(string state)
        {
            return state == "failed" || state == "stopped" || state == "restore-failed" || state == "not-effective";
        }

        private static Label TextLabel(string text, float size, bool bold, Color color)
        {
            return new Label
            {
                Text = text,
                Font = Theme.UI(size, bold),
                ForeColor = color,
                BackColor = Color.Transparent,
                UseMnemonic = false,
                UseCompatibleTextRendering = false
            };
        }

        private static int Measure(Label label, int width)
        {
            return TextRenderer.MeasureText(label.Text, label.Font, new Size(width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (GraphicsPath path = Theme.TechPath(new Rectangle(0, 0, Width - 1, Height - 1), Theme.S(12)))
            using (var outline = new Pen(Theme.StrokeHi))
            using (var accent = new Pen(Theme.Accent, Math.Max(1, Theme.S(2))))
            using (var divider = new Pen(Theme.Stroke))
            {
                e.Graphics.DrawPath(outline, path);
                e.Graphics.DrawLine(accent, Theme.S(1), Theme.S(1), Theme.S(116), Theme.S(1));
                e.Graphics.DrawLine(divider, Theme.S(26), footerTop, Width - Theme.S(26), footerTop);
            }
        }
    }
}
