using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;

namespace DisplayShot
{
    /// <summary>Window auto-detection: every visible top-level window (in Z-order) followed by all its
    /// child windows. Built once, before the screen is captured.</summary>
    internal sealed class WindowList
    {
        struct Entry
        {
            public Rectangle Rect;   // overlay client coordinates
            public long Area;
            public int ZIndex;       // 1-based index of the top-level window in Z-order (1 = topmost); children inherit it
        }

        readonly List<Entry> entries = new List<Entry>();
        readonly Rectangle screenBounds;
        readonly Point origin;
        int topLevelIndex;
        IntPtr coveredRgn;
        IntPtr diffRgn;

        /// <param name="virtualScreen">Overlay bounds; rectangles are stored relative to its top-left.</param>
        public WindowList(Rectangle virtualScreen)
        {
            screenBounds = virtualScreen;
            origin = virtualScreen.Location;
            coveredRgn = CreateRectRgn(0, 0, 0, 0);
            diffRgn = CreateRectRgn(0, 0, 0, 0);
            try
            {
                Native.EnumWindows(OnTopLevel, IntPtr.Zero);
            }
            finally
            {
                if (coveredRgn != IntPtr.Zero) { DeleteObject(coveredRgn); coveredRgn = IntPtr.Zero; }
                if (diffRgn != IntPtr.Zero) { DeleteObject(diffRgn); diffRgn = IntPtr.Zero; }
            }
            // Desktop record: the whole overlay, last resort when nothing else contains the point.
            Entry desktop = new Entry();
            desktop.Rect = new Rectangle(Point.Empty, virtualScreen.Size);
            desktop.Area = (long)virtualScreen.Width * virtualScreen.Height;
            desktop.ZIndex = topLevelIndex + 1;
            entries.Add(desktop);
        }

        bool OnTopLevel(IntPtr hWnd, IntPtr lParam)
        {
            if (!Native.IsWindowVisible(hWnd) || !IsWindowEnabled(hWnd) || Native.IsIconic(hWnd)) return true;
            Native.RECT r;
            if (!Native.GetWindowRect(hWnd, out r)) return true;
            if (r.Right <= r.Left || r.Bottom <= r.Top) return true;
            if (r.Right <= screenBounds.Left || r.Left >= screenBounds.Right || r.Bottom <= screenBounds.Top || r.Top >= screenBounds.Bottom) return true;
            if (IsCloaked(hWnd)) return true;

            bool isTop = (Native.GetWindowLong(hWnd, Native.GWL_STYLE) & Native.WS_CHILD) == 0;
            if (isTop && coveredRgn != IntPtr.Zero)
            {
                IntPtr target = CreateRectRgn(r.Left, r.Top, r.Right, r.Bottom);
                try
                {
                    if (CombineRgn(diffRgn, target, coveredRgn, RGN_DIFF) == NULLREGION) return true;
                    CombineRgn(coveredRgn, coveredRgn, target, RGN_OR);
                }
                finally
                {
                    DeleteObject(target);
                }
            }

            topLevelIndex++;
            Add(r, topLevelIndex);
            Native.EnumChildWindows(hWnd, OnChild, IntPtr.Zero);   // all descendants, pre-order
            return true;
        }

        bool OnChild(IntPtr hWnd, IntPtr lParam)
        {
            if (!Native.IsWindowVisible(hWnd) || !IsWindowEnabled(hWnd)) return true;
            Native.RECT r;
            if (!Native.GetWindowRect(hWnd, out r)) return true;
            if (r.Right <= r.Left || r.Bottom <= r.Top) return true;
            Add(r, topLevelIndex);
            return true;
        }

        void Add(Native.RECT r, int zIndex)
        {
            Entry e = new Entry();
            e.Rect = Rectangle.FromLTRB(r.Left - origin.X, r.Top - origin.Y, r.Right - origin.X, r.Bottom - origin.Y);
            e.Area = (long)e.Rect.Width * e.Rect.Height;
            e.ZIndex = zIndex;
            entries.Add(e);
        }

        /// <summary>Among the rectangles containing the point, those of the topmost top-level window win,
        /// then the smallest area (so a browser's content area beats its frame). Empty if none.</summary>
        public Rectangle HitTest(Point p)
        {
            bool found = false;
            Entry best = new Entry();
            for (int i = 0; i < entries.Count; i++)
            {
                Entry e = entries[i];
                // Entries are inserted in non-decreasing ZIndex order; once we pass the matched top-level window, no later entry can win.
                if (found && e.ZIndex > best.ZIndex) break;
                if (!e.Rect.Contains(p)) continue;   // right/bottom exclusive, like PtInRect
                if (!found || e.Area < best.Area)
                {
                    best = e;
                    found = true;
                }
            }
            return found ? best.Rect : Rectangle.Empty;
        }

        /// <summary>DWM-cloaked windows (suspended UWP apps, other virtual desktops) are invisible but report
        /// IsWindowVisible = true; skipping them avoids highlighting ghosts.</summary>
        static bool IsCloaked(IntPtr hWnd)
        {
            int cloaked;
            return Native.DwmGetWindowAttribute(hWnd, Native.DWMWA_CLOAKED, out cloaked, 4) == 0 && cloaked != 0;
        }

        const int RGN_OR = 2, RGN_DIFF = 4, NULLREGION = 1;
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hWnd);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int l, int t, int r, int b);
        [DllImport("gdi32.dll")] static extern int CombineRgn(IntPtr dst, IntPtr a, IntPtr b, int mode);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    }
}
