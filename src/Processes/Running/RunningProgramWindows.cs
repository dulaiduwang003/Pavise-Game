using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace PaviseApp
{
    // 选择器按需发现进程 不依赖游戏渲染窗口的准入条件
    internal static class RunningProgramWindows
    {
        private delegate bool WindowCallback(IntPtr window, IntPtr state);

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect { public int Left, Top, Right, Bottom; }

        internal static HashSet<int> Capture(out bool succeeded)
        {
            var result = new HashSet<int>();
            succeeded = EnumerateApplicationWindows(delegate(IntPtr window, int pid) { result.Add(pid); });
            return result;
        }

        // 一个进程的应用窗口概况 MCP 列运行进程时标出窗口标题 前台 最小化和隐藏到托盘
        internal sealed class WindowFacts
        {
            internal string Title;
            internal bool Visible;
            internal bool Minimized;
            internal bool Foreground;
        }

        internal static Dictionary<int, WindowFacts> CaptureFacts(out bool succeeded)
        {
            var result = new Dictionary<int, WindowFacts>();
            IntPtr foreground = GetForegroundWindow();
            succeeded = EnumerateApplicationWindows(delegate(IntPtr window, int pid)
            {
                WindowFacts facts;
                if (!result.TryGetValue(pid, out facts)) result[pid] = facts = new WindowFacts();
                bool visible = IsWindowVisible(window);
                if (window == foreground) facts.Foreground = true;
                // 可见窗口优先 隐藏窗口只在还没有标题时补上
                if (visible && !facts.Visible)
                {
                    facts.Visible = true;
                    facts.Minimized = IsIconic(window);
                    string title = WindowTitle(window);
                    if (title.Length > 0 || facts.Title == null) facts.Title = title;
                }
                else if (facts.Title == null || facts.Title.Length == 0 && !facts.Visible)
                {
                    facts.Title = WindowTitle(window);
                }
            });
            return result;
        }

        private static string WindowTitle(IntPtr window)
        {
            int length = GetWindowTextLength(window);
            if (length <= 0) return "";
            var text = new StringBuilder(Math.Min(length, 1024) + 1);
            GetWindowText(window, text, text.Capacity);
            return text.ToString();
        }

        private static bool EnumerateApplicationWindows(Action<IntPtr, int> found)
        {
            try
            {
                return EnumWindows(delegate(IntPtr window, IntPtr state)
                {
                    try
                    {
                        Rect bounds;
                        bool hasBounds = GetWindowRect(window, out bounds)
                            && bounds.Right > bounds.Left && bounds.Bottom > bounds.Top;
                        if (IsApplicationWindow(IsWindowVisible(window), GetWindow(window, 4) != IntPtr.Zero,
                            unchecked((uint)GetWindowLong(window, -16)),
                            unchecked((uint)GetWindowLong(window, -20)), hasBounds))
                        {
                            uint pid;
                            GetWindowThreadProcessId(window, out pid);
                            if (pid > 0 && pid <= int.MaxValue) found(window, (int)pid);
                        }
                    }
                    catch { }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return false;
        }

        internal static bool IsApplicationWindow(bool visible, bool owned, uint style, uint extendedStyle, bool hasBounds)
        {
            const uint child = 0x40000000, caption = 0x00c00000, appWindow = 0x00040000, toolWindow = 0x00000080;
            if (!hasBounds || (style & child) != 0) return false;
            // 托盘及虚拟桌面应用的隐藏或最小化主窗口仍然有效
            if ((extendedStyle & appWindow) != 0) return true;
            return !owned && (extendedStyle & toolWindow) == 0
                && (visible || (style & caption) == caption);
        }

        [DllImport("user32.dll")] private static extern bool EnumWindows(WindowCallback callback, IntPtr state);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, uint command);
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Rect bounds);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextLength(IntPtr window);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr window, StringBuilder text, int maxCount);
    }
}
