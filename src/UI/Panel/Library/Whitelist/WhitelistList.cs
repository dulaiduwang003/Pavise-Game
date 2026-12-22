using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PaviseApp
{
    // 白名单滚动容器 按 key 复用行控件 负责布局 选中 键盘和空列表状态
    // 行的点击只选中 开关 详情 删除各自通过事件交给页面处理
    internal sealed class WhitelistList : ScrollableControl
    {
        private readonly List<WhitelistRow> rows = new List<WhitelistRow>();
        private readonly Dictionary<string, WhitelistRow> pool = new Dictionary<string, WhitelistRow>(StringComparer.OrdinalIgnoreCase);
        private string selectedKey;

        internal event EventHandler SelectionChanged;
        internal event EventHandler DetailsRequested;
        internal event EventHandler DeleteRequested;
        internal event EventHandler ToggleRequested;

        internal WhitelistList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            AutoScroll = true;
            BackColor = Theme.Bg;
            TabStop = true;
        }

        internal PanelForm.WhitelistItem SelectedItem
        {
            get
            {
                WhitelistRow row = SelectedRow;
                return (row == null) ? null : row.Item;
            }
        }

        internal WhitelistRow SelectedRow
        {
            get
            {
                if (selectedKey == null)
                {
                    return null;
                }
                WhitelistRow row;
                return pool.TryGetValue(selectedKey, out row) && row.Visible ? row : null;
            }
        }

        internal void Rebind(IList<PanelForm.WhitelistItem> items)
        {
            SuspendLayout();
            try
            {
                HashSet<string> previousKeys = new HashSet<string>(pool.Keys, StringComparer.OrdinalIgnoreCase);
                HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                rows.Clear();
                int count = (items == null) ? 0 : items.Count;
                for (int i = 0; i < count; i++)
                {
                    PanelForm.WhitelistItem item = items[i];
                    if (item == null)
                    {
                        continue;
                    }
                    string key = string.IsNullOrEmpty(item.Key) ? ("row:" + i) : item.Key;
                    WhitelistRow row;
                    if (!pool.TryGetValue(key, out row))
                    {
                        row = new WhitelistRow();
                        Hook(row);
                        pool[key] = row;
                        Controls.Add(row);
                    }
                    row.AttachContextMenu(ContextMenuStrip);
                    used.Add(key);
                    row.Bind(item);
                    row.Visible = true;
                    rows.Add(row);
                }
                foreach (KeyValuePair<string, WhitelistRow> pair in pool)
                {
                    if (!used.Contains(pair.Key))
                    {
                        pair.Value.Visible = false;
                    }
                }
                for (int i = 0; i < rows.Count; i++)
                {
                    Controls.SetChildIndex(rows[i], i);
                }
                AutoScrollMinSize = new Size(0, rows.Count * Theme.S(56));
                int maxScroll = Math.Max(0, rows.Count * Theme.S(56) - Math.Max(1, ClientSize.Height));
                if (-AutoScrollPosition.Y > maxScroll)
                {
                    AutoScrollPosition = Point.Empty;
                }
                PerformLayout();
                if (selectedKey == null || !pool.ContainsKey(selectedKey) || !pool[selectedKey].Visible)
                {
                    selectedKey = null;
                    for (int i = 0; i < rows.Count; i++)
                    {
                        if (!previousKeys.Contains(rows[i].Item.Key))
                        {
                            selectedKey = rows[i].Item.Key;
                            break;
                        }
                    }
                    if (selectedKey == null)
                    {
                        selectedKey = (rows.Count > 0) ? rows[0].Item.Key : null;
                    }
                }
                ApplySelection();
            }
            finally
            {
                ResumeLayout();
            }
            ClampScroll();
            Invalidate();
        }

        internal void SelectRow(WhitelistRow row)
        {
            string key = (row == null) ? null : row.Item.Key;
            if (string.Equals(selectedKey, key, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            selectedKey = key;
            ApplySelection();
            if (SelectionChanged != null)
            {
                SelectionChanged(this, EventArgs.Empty);
            }
        }

        private void Hook(WhitelistRow row)
        {
            row.EnableFileDrop(ForwardFileDragEnter, ForwardFileDragDrop);
            row.SelectionRequested += delegate
            {
                SelectRow(row);
                Focus();
            };
            row.DetailsRequested += delegate
            {
                SelectRow(row);
                if (DetailsRequested != null)
                {
                    DetailsRequested(this, EventArgs.Empty);
                }
            };
            row.ToggleRequested += delegate
            {
                SelectRow(row);
                if (ToggleRequested != null)
                {
                    ToggleRequested(row, EventArgs.Empty);
                }
            };
        }

        private void ApplySelection()
        {
            for (int i = 0; i < rows.Count; i++)
            {
                rows[i].SetSelected(string.Equals(rows[i].Item.Key, selectedKey, StringComparison.OrdinalIgnoreCase));
            }
        }

        private void MoveSelection(int delta)
        {
            if (rows.Count == 0)
            {
                return;
            }
            int index = rows.IndexOf(SelectedRow);
            if (index < 0)
            {
                index = 0;
            }
            index = Math.Max(0, Math.Min(rows.Count - 1, index + delta));
            SelectRow(rows[index]);
            ScrollControlIntoView(rows[index]);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            int height = Theme.S(56);
            int totalHeight = rows.Count * height;
            if (AutoScrollMinSize.Height != totalHeight)
            {
                AutoScrollMinSize = new Size(0, totalHeight);
            }
            PlaceRows(height);
            base.OnLayout(e);
            PlaceRows(height);
            ClampScroll();
        }

        private void PlaceRows(int height)
        {
            int width = Width - 1;
            if (rows.Count * height > Height) width -= SystemInformation.VerticalScrollBarWidth;
            int top = AutoScrollPosition.Y;
            for (int i = 0; i < rows.Count; i++)
            {
                rows[i].SetBounds(0, top + i * height, Math.Max(1, width), height);
            }
        }

        private void ClampScroll()
        {
            int rowHeight = (rows.Count > 0) ? rows[0].Height : Theme.S(56);
            int content = rows.Count * Math.Max(1, rowHeight);
            int max = Math.Max(0, content - ClientSize.Height);
            int offset = -AutoScrollPosition.Y;
            if (offset < 0)
            {
                AutoScrollPosition = Point.Empty;
            }
            else if (offset > max)
            {
                AutoScrollPosition = new Point(0, max);
            }
        }

        protected override void OnClientSizeChanged(EventArgs e)
        {
            base.OnClientSizeChanged(e);
            ClampScroll();
        }

        protected override void OnScroll(ScrollEventArgs se)
        {
            base.OnScroll(se);
            ClampScroll();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ClampScroll();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ClampScroll();
        }

        protected override void OnContextMenuStripChanged(EventArgs e)
        {
            base.OnContextMenuStripChanged(e);
            foreach (WhitelistRow row in pool.Values)
            {
                row.AttachContextMenu(ContextMenuStrip);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Right)
            {
                WhitelistRow row = RowAt(e.Y);
                if (row != null)
                {
                    SelectRow(row);
                    Focus();
                }
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (Focused)
            {
                switch (keyData)
                {
                    case Keys.Up:
                        MoveSelection(-1);
                        return true;
                    case Keys.Down:
                        MoveSelection(1);
                        return true;
                    case Keys.Space:
                        if (SelectedRow != null && SelectedRow.ToggleVisible)
                        {
                            SelectedRow.RequestToggle();
                            return true;
                        }
                        break;
                    case Keys.Delete:
                        if (DeleteRequested != null)
                        {
                            DeleteRequested(this, EventArgs.Empty);
                        }
                        return true;
                    case Keys.Enter:
                        if (DetailsRequested != null && SelectedItem != null && (SelectedItem.Automatic || SelectedItem.DetailsAvailable))
                        {
                            DetailsRequested(this, EventArgs.Empty);
                        }
                        return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void ForwardFileDragEnter(object sender, DragEventArgs e)
        {
            OnDragEnter(e);
        }

        private void ForwardFileDragDrop(object sender, DragEventArgs e)
        {
            OnDragDrop(e);
        }

        private WhitelistRow RowAt(int y)
        {
            int index = (y - AutoScrollPosition.Y) / Theme.S(56);
            return (index >= 0 && index < rows.Count) ? rows[index] : null;
        }
    }
}
