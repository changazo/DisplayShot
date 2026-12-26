using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    /// <summary>
    /// Scoped, transient live desktop pointing overlay window (P3-06, R-38).
    /// Non-focus-stealing, click-through ONLY while recovery route is verified, automatically hides
    /// all marks whenever foreground window, target bounds, monitor topology, or TTL goes stale.
    /// Zero mouse/keyboard actuation, zero passive observation.
    /// </summary>
    internal sealed class LivePointingOverlayForm : Form
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private readonly LivePointingEngine _engine;
        private readonly Timer _pollTimer = new Timer();
        private readonly EventHandler _onThemeChanged;
        private LivePointingSession _snapshot;

        public LivePointingOverlayForm(LivePointingEngine engine)
        {
            _engine = engine;
            AutoScaleMode = AutoScaleMode.None;
            float scale = DpiLayout.ScaleForForm(this);

            Text = "DisplayShot Eccentric — Transient Pointing Overlay";
            Font = DpiLayout.UiFont(scale, 12f, false);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

            _onThemeChanged = delegate
            {
                if (IsDisposed) return;
                if (InvokeRequired)
                {
                    try { BeginInvoke(new Action(Invalidate)); } catch { }
                    return;
                }
                Invalidate();
            };
            EccentricUiTheme.ThemeChanged += _onThemeChanged;

            _pollTimer.Interval = 250;
            _pollTimer.Tick += delegate { RefreshState(); };
            _pollTimer.Start();
            RefreshState();
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
                if (_snapshot != null && _snapshot.ClickThrough && _engine.RecoveryRouteAvailable)
                    cp.ExStyle |= Native.WS_EX_TRANSPARENT;
                return cp;
            }
        }

        public void RefreshState()
        {
            IntPtr fg = IntPtr.Zero;
            IntRect targetRect = IntRect.Empty;
            IntRect[] topo = null;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                try { fg = GetForegroundWindow(); } catch { }
                Screen[] screens = Screen.AllScreens;
                topo = new IntRect[screens.Length];
                for (int i = 0; i < screens.Length; i++) topo[i] = IntRect.FromDrawingRectangle(screens[i].Bounds);
                LivePointingSession cur = _engine.GetSnapshot(DateTime.UtcNow);
                if (cur != null && cur.AnchoredTargetWindowHandle != 0)
                {
                    RECT r;
                    if (GetWindowRect(new IntPtr(cur.AnchoredTargetWindowHandle), out r))
                        targetRect = IntRect.FromLtrb(r.Left, r.Top, r.Right, r.Bottom);
                }
            }

            _snapshot = _engine.EvaluateEnvironment(fg.ToInt64(), targetRect, topo, DateTime.UtcNow);
            if (_snapshot == null || _snapshot.State != PointingVisibilityState.Active || _snapshot.Marks.Count == 0)
            {
                if (Visible) Hide();
                return;
            }

            Bounds = _snapshot.AnchoredScreenBounds.ToDrawingRectangle();
            if (!Visible) Show();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Color.Magenta);
            if (_snapshot == null || _snapshot.State != PointingVisibilityState.Active) return;

            EccentricPalette p = EccentricUiTheme.Current;
            float scale = DpiLayout.ScaleForForm(this);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            float borderWidth = Math.Max(1.5f, 2f * scale);
            using (Pen borderPen = new Pen(p.Grape, borderWidth))
            {
                borderPen.DashStyle = DashStyle.Dash;
                g.DrawRectangle(borderPen, 1, 1, Math.Max(1, ClientSize.Width - 3), Math.Max(1, ClientSize.Height - 3));
            }

            Font labelFont = DpiLayout.UiFont(scale, 12f, true);
            int padX = DpiLayout.S(8, scale);
            int lblH = DpiLayout.S(22, scale);
            int lblMinW = DpiLayout.S(60, scale);
            int lblMaxW = DpiLayout.S(280, scale);
            int lblRadius = DpiLayout.S(6, scale);
            int edgeMargin = DpiLayout.S(2, scale);
            int gapY = DpiLayout.S(4, scale);
            float markWidth = Math.Max(2f, 3f * scale);

            for (int i = 0; i < _snapshot.Marks.Count; i++)
            {
                TransientPointingMark m = _snapshot.Marks[i];
                Color col = p.Blush;
                try
                {
                    if (!string.IsNullOrEmpty(m.ColorHex))
                        col = ColorTranslator.FromHtml(m.ColorHex);
                }
                catch { }
                Rectangle r = m.Bounds.ToDrawingRectangle();
                using (Pen markPen = new Pen(col, markWidth))
                {
                    if (m.Kind == "pulse_ring") g.DrawEllipse(markPen, r);
                    else g.DrawRectangle(markPen, r);
                }
                if (!string.IsNullOrEmpty(m.Label))
                {
                    Size measured = TextRenderer.MeasureText(m.Label, labelFont);
                    int lblW = Math.Min(lblMaxW, Math.Max(lblMinW, measured.Width + padX * 2));
                    int maxX = Math.Max(edgeMargin, ClientSize.Width - lblW - edgeMargin);
                    int lx = Math.Max(edgeMargin, Math.Min(r.X, maxX));
                    int ly = Math.Max(edgeMargin, r.Y - lblH - gapY);
                    Rectangle lblRect = new Rectangle(lx, ly, lblW, lblH);

                    Theme.FillRounded(g, lblRect, lblRadius, p.Background);
                    Theme.DrawRounded(g, lblRect, lblRadius, p.Grape);

                    Rectangle textRect = new Rectangle(
                        lblRect.X + padX,
                        lblRect.Y,
                        Math.Max(1, lblRect.Width - padX * 2),
                        lblRect.Height);
                    TextRenderer.DrawText(
                        g,
                        m.Label,
                        labelFont,
                        textRect,
                        p.Lavender,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EccentricUiTheme.ThemeChanged -= _onThemeChanged;
            _pollTimer.Stop();
            _pollTimer.Dispose();
            base.OnFormClosed(e);
        }

        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    }
}
