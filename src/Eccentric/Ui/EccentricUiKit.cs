using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    internal enum ButtonVariant
    {
        Secondary = 0,
        Primary = 1,
        Ghost = 2,
        Danger = 3,
        Success = 4
    }

    internal enum BadgeTone
    {
        Neutral = 0,
        Accent = 1,
        Danger = 2,
        Success = 3,
        Warning = 4
    }

    internal interface IThemedControl
    {
        void ApplyPalette(EccentricPalette palette);
    }

    /// <summary>
    /// Live appearance authority for all Eccentric forms and controls (P3-04).
    /// Completely isolated from DisplayShot Basic's fixed Theme.cs.
    /// </summary>
    internal static class EccentricUiTheme
    {
        static EccentricPalette current;

        public static event EventHandler ThemeChanged;

        public static EccentricPalette Current
        {
            get
            {
                if (current == null) RefreshFromSettings(false);
                return current;
            }
        }

        public static void RefreshFromSettings(bool notify)
        {
            EccentricThemeMode mode = EccentricPalette.ParseMode(EccentricSettings.Current.AppearanceTheme);
            SetMode(mode, notify);
        }

        public static void SetMode(EccentricThemeMode mode, bool notify)
        {
            current = EccentricPalette.ForMode(mode);
            if (notify && ThemeChanged != null)
            {
                try { ThemeChanged(null, EventArgs.Empty); } catch { }
            }
        }

        public static void ApplyToForm(Form form, EccentricPalette palette)
        {
            if (form == null) return;
            EccentricPalette p = palette ?? Current;
            form.BackColor = p.Background;
            form.ForeColor = p.Lavender;
            DwmTitleBar.ApplySafe(form, p);
            ApplyTree(form, p);
        }

        public static void ApplyTree(Control root, EccentricPalette palette)
        {
            if (root == null) return;
            EccentricPalette p = palette ?? Current;

            for (int i = 0; i < root.Controls.Count; i++)
            {
                Control c = root.Controls[i];
                ApplySingle(c, p);
                if (c.HasChildren) ApplyTree(c, p);
            }
        }

        static void ApplySingle(Control c, EccentricPalette p)
        {
            IThemedControl custom = c as IThemedControl;
            if (custom != null)
            {
                custom.ApplyPalette(p);
                return;
            }

            if (c is DataGridView)
            {
                DataGridView dg = (DataGridView)c;
                dg.BackgroundColor = p.Surface;
                dg.GridColor = p.Slate;
                dg.BorderStyle = BorderStyle.None;
                dg.EnableHeadersVisualStyles = false;
                dg.DefaultCellStyle.BackColor = p.Surface;
                dg.DefaultCellStyle.ForeColor = p.Lavender;
                dg.DefaultCellStyle.SelectionBackColor = p.Grape;
                dg.DefaultCellStyle.SelectionForeColor = p.AccentText;
                dg.AlternatingRowsDefaultCellStyle.BackColor = p.IsLight ? p.Background : p.Charcoal;
                dg.AlternatingRowsDefaultCellStyle.ForeColor = p.Lavender;
                dg.ColumnHeadersDefaultCellStyle.BackColor = p.Charcoal;
                dg.ColumnHeadersDefaultCellStyle.ForeColor = p.Lavender;
                dg.ColumnHeadersDefaultCellStyle.SelectionBackColor = p.Charcoal;
                dg.RowHeadersDefaultCellStyle.BackColor = p.Charcoal;
                dg.RowHeadersDefaultCellStyle.ForeColor = p.Muted;
                return;
            }

            if (c is ListView)
            {
                c.BackColor = p.Surface;
                c.ForeColor = p.Lavender;
                return;
            }

            if (c is TextBoxBase || c is ListControl || c is NumericUpDown)
            {
                c.BackColor = p.Surface;
                c.ForeColor = p.Lavender;
                return;
            }

            if (c is Button)
            {
                Button b = (Button)c;
                b.FlatStyle = FlatStyle.Flat;
                bool isPrimary = string.Equals(b.Tag as string, "primary", StringComparison.OrdinalIgnoreCase);
                bool isDanger = string.Equals(b.Tag as string, "danger", StringComparison.OrdinalIgnoreCase);
                if (isPrimary)
                {
                    b.BackColor = p.Grape;
                    b.ForeColor = p.AccentText;
                    b.FlatAppearance.BorderColor = p.GrapeLight;
                }
                else if (isDanger)
                {
                    b.BackColor = p.Danger;
                    b.ForeColor = p.AccentText;
                    b.FlatAppearance.BorderColor = p.DangerHover;
                }
                else
                {
                    b.BackColor = p.Charcoal;
                    b.ForeColor = p.Lavender;
                    b.FlatAppearance.BorderColor = p.Slate;
                }
                return;
            }

            if (c is CheckBox || c is RadioButton)
            {
                ((ButtonBase)c).UseMnemonic = false;
                c.ForeColor = p.Lavender;
                return;
            }

            if (c is Label)
            {
                ((Label)c).UseMnemonic = false;
                string tag = c.Tag as string;
                if (string.Equals(tag, "muted", StringComparison.OrdinalIgnoreCase))
                    c.ForeColor = p.Muted;
                else if (string.Equals(tag, "accent", StringComparison.OrdinalIgnoreCase))
                    c.ForeColor = p.Blush;
                else if (string.Equals(tag, "warning", StringComparison.OrdinalIgnoreCase))
                    c.ForeColor = p.Warning;
                else
                    c.ForeColor = p.Lavender;
                return;
            }

            if (c is SplitContainer)
            {
                SplitContainer sc = (SplitContainer)c;
                sc.BackColor = p.Slate;
                sc.Panel1.BackColor = p.Background;
                sc.Panel2.BackColor = p.Background;
                return;
            }

            if (c is Panel || c is GroupBox)
            {
                string tag = c.Tag as string;
                if (string.Equals(tag, "surface", StringComparison.OrdinalIgnoreCase))
                    c.BackColor = p.Surface;
                else if (string.Equals(tag, "card", StringComparison.OrdinalIgnoreCase))
                    c.BackColor = p.Charcoal;
                else if (c.BackColor != Color.Transparent)
                    c.BackColor = p.Background;
                c.ForeColor = p.Lavender;
            }
        }

        public static ToolStripRenderer CreateMenuRenderer(EccentricPalette palette)
        {
            return new ThemedMenuRenderer(palette ?? Current);
        }

        sealed class ThemedMenuRenderer : ToolStripProfessionalRenderer
        {
            readonly EccentricPalette p;

            public ThemedMenuRenderer(EccentricPalette palette) : base(new ThemedMenuColors(palette))
            {
                p = palette;
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                if (!e.Item.Enabled)
                    e.TextColor = p.Muted;
                else if (e.Item.Selected)
                    e.TextColor = p.AccentText;
                else
                    e.TextColor = p.Lavender;
                base.OnRenderItemText(e);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                Rectangle r = new Rectangle(e.ImageRectangle.X + 2, e.Item.ContentRectangle.Y + (e.Item.ContentRectangle.Height - 14) / 2, 14, 14);
                Theme.FillRounded(e.Graphics, r, 3, p.Grape);
                using (Pen pen = new Pen(p.AccentText, 1.8f))
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    e.Graphics.DrawLines(pen, new[]
                    {
                        new PointF(r.X + 3.4f, r.Y + 7.3f),
                        new PointF(r.X + 6.0f, r.Y + 9.8f),
                        new PointF(r.X + 10.8f, r.Y + 4.2f)
                    });
                }
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y = e.Item.Height / 2;
                using (Pen pen = new Pen(p.Slate)) e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
            }
        }

        sealed class ThemedMenuColors : ProfessionalColorTable
        {
            readonly EccentricPalette p;
            public ThemedMenuColors(EccentricPalette palette) { p = palette; }
            public override Color ToolStripDropDownBackground { get { return p.Background; } }
            public override Color MenuBorder { get { return p.Slate; } }
            public override Color MenuItemBorder { get { return p.Grape; } }
            public override Color MenuItemSelected { get { return p.Grape; } }
            public override Color MenuItemSelectedGradientBegin { get { return p.Grape; } }
            public override Color MenuItemSelectedGradientEnd { get { return p.Grape; } }
            public override Color CheckBackground { get { return p.Background; } }
            public override Color CheckSelectedBackground { get { return p.Grape; } }
            public override Color CheckPressedBackground { get { return p.Grape; } }
            public override Color ImageMarginGradientBegin { get { return p.Background; } }
            public override Color ImageMarginGradientMiddle { get { return p.Background; } }
            public override Color ImageMarginGradientEnd { get { return p.Background; } }
            public override Color SeparatorDark { get { return p.Slate; } }
            public override Color SeparatorLight { get { return p.Background; } }
        }
    }

    /// <summary>
    /// Windows 10/11 immersive dark/light titlebar integration via DwmSetWindowAttribute.
    /// Completely safe no-op on Linux/Mono or unsupported OS builds.
    /// </summary>
    internal static class DwmTitleBar
    {
        const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
        const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
        const int DWMWA_CAPTION_COLOR = 35;
        const int DWMWA_TEXT_COLOR = 36;

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void ApplySafe(Form form, EccentricPalette palette)
        {
            if (form == null || palette == null) return;
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;

            if (form.IsHandleCreated)
            {
                ApplyHandle(form.Handle, palette);
            }
            else
            {
                EventHandler onCreated = null;
                onCreated = delegate
                {
                    form.HandleCreated -= onCreated;
                    ApplyHandle(form.Handle, EccentricUiTheme.Current);
                };
                form.HandleCreated += onCreated;
            }
        }

        static void ApplyHandle(IntPtr hwnd, EccentricPalette p)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int dark = p.IsLight ? 0 : 1;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref dark, sizeof(int));

                // Win11 COLORREF is 0x00BBGGRR
                int cap = (p.Background.B << 16) | (p.Background.G << 8) | p.Background.R;
                int txt = (p.Lavender.B << 16) | (p.Lavender.G << 8) | p.Lavender.R;
                DwmSetWindowAttribute(hwnd, DWMWA_CAPTION_COLOR, ref cap, sizeof(int));
                DwmSetWindowAttribute(hwnd, DWMWA_TEXT_COLOR, ref txt, sizeof(int));
            }
            catch { }
        }
    }

    /// <summary>
    /// Theme-aware loader for Eccentric's supersampled PNG glyphs and distinct tray badge icon.
    /// Recolors monochrome Lavender glyphs cleanly to palette foreground/accent while preserving smooth alpha.
    /// </summary>
    internal static class EccentricAssets
    {
        static readonly Dictionary<string, Bitmap> tintedCache = new Dictionary<string, Bitmap>();

        public static Bitmap Glyph(string name, int size, Color? tintColor)
        {
            Bitmap baseBmp = Assets.Glyph(name, size);
            if (baseBmp == null) return null;
            if (!tintColor.HasValue) return baseBmp;

            Color c = tintColor.Value;
            // Default dark Lavender needs zero recolor
            if (c.R == 0xED && c.G == 0xE5 && c.B == 0xFF) return baseBmp;

            string key = name + "@" + size + "#" + c.ToArgb().ToString("X8");
            Bitmap cached;
            if (tintedCache.TryGetValue(key, out cached)) return cached;

            Bitmap recolored = new Bitmap(baseBmp.Width, baseBmp.Height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(recolored))
            using (ImageAttributes ia = new ImageAttributes())
            {
                // Replace RGB with target color while keeping exact supersampled alpha channel
                ColorMatrix cm = new ColorMatrix(new float[][]
                {
                    new float[] { 0f, 0f, 0f, 0f, 0f },
                    new float[] { 0f, 0f, 0f, 0f, 0f },
                    new float[] { 0f, 0f, 0f, 0f, 0f },
                    new float[] { 0f, 0f, 0f, 1f, 0f },
                    new float[] { c.R / 255f, c.G / 255f, c.B / 255f, 0f, 1f }
                });
                ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                g.DrawImage(baseBmp, new Rectangle(0, 0, baseBmp.Width, baseBmp.Height),
                    0, 0, baseBmp.Width, baseBmp.Height, GraphicsUnit.Pixel, ia);
            }
            tintedCache[key] = recolored;
            return recolored;
        }

        public static Bitmap AppLogo()
        {
            return Assets.Get("eccentric-logo.png") ?? Assets.Get("logo.png");
        }

        public static Icon CreateEccentricTrayIcon()
        {
            try
            {
                Bitmap logo = AppLogo();
                if (logo != null)
                {
                    using (Bitmap sized = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
                    {
                        using (Graphics g = Graphics.FromImage(sized))
                        {
                            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                            g.DrawImage(logo, new Rectangle(0, 0, 32, 32));
                        }
                        IntPtr hIcon = sized.GetHicon();
                        try
                        {
                            using (Icon tmp = Icon.FromHandle(hIcon))
                                return (Icon)tmp.Clone();
                        }
                        finally
                        {
                            DestroyIcon(hIcon);
                        }
                    }
                }
            }
            catch { }
            return null;
        }

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool DestroyIcon(IntPtr hIcon);
    }

    /// <summary>
    /// Per-monitor DPI scaling utilities and pure testable responsive layout math (PerMonitorV2, CFG-10).
    /// </summary>
    internal static class DpiLayout
    {
        static readonly Dictionary<string, Font> fontCache = new Dictionary<string, Font>();

        public static float ScaleForForm(Form form)
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return 1.0f;
            try
            {
                Point pt = form != null && form.IsHandleCreated
                    ? new Point(form.Left + form.Width / 2, form.Top + form.Height / 2)
                    : Cursor.Position;
                float s = Native.MonitorScale(pt);
                if (s >= 0.75f && s <= 4.0f) return s;
            }
            catch { }
            return 1.0f;
        }

        public static int S(int px, float scale)
        {
            if (px == 0) return 0;
            int sign = px < 0 ? -1 : 1;
            int v = (int)Math.Round(Math.Abs(px) * scale);
            return sign * Math.Max(1, v);
        }

        public static Size Sz(int w, int h, float scale)
        {
            return new Size(S(w, scale), S(h, scale));
        }

        public static Font UiFont(float scale, float basePx, bool semibold)
        {
            string family = semibold ? "Segoe UI Semibold" : "Segoe UI";
            return CachedFont(family, basePx, scale, semibold ? FontStyle.Bold : FontStyle.Regular);
        }

        public static Font MonoFont(float scale, float basePx)
        {
            return CachedFont("Consolas", basePx, scale, FontStyle.Regular);
        }

        static Font CachedFont(string family, float basePx, float scale, FontStyle style)
        {
            float px = Math.Max(9f, (float)Math.Round(basePx * scale, 1));
            string key = family + "|" + px.ToString("0.0") + "|" + (int)style;
            Font f;
            if (!fontCache.TryGetValue(key, out f))
            {
                try { f = new Font(family, px, style, GraphicsUnit.Pixel); }
                catch { f = new Font(FontFamily.GenericSansSerif, px, style, GraphicsUnit.Pixel); }
                fontCache[key] = f;
            }
            return f;
        }

        /// <summary>
        /// Pure responsive toolbar layout calculator ensuring zero clipping on narrow/portrait monitors
        /// (e.g., 1080px portrait at 125%/150%/200% DPI). Wraps cleanly to 2 rows when single-row exceeds maxWidth.
        /// </summary>
        public static Size ComputeResponsiveToolbarSize(
            int totalItems,
            int itemWidthPx,
            int itemHeightPx,
            int gapPx,
            int padXPx,
            int padYPx,
            int maxAvailableWidthPx,
            out int rows,
            out int colsPerRow)
        {
            if (totalItems <= 0)
            {
                rows = 1;
                colsPerRow = 0;
                return new Size(padXPx * 2, itemHeightPx + padYPx * 2);
            }

            int singleWidth = padXPx * 2 + totalItems * itemWidthPx + Math.Max(0, totalItems - 1) * gapPx;
            if (singleWidth <= maxAvailableWidthPx || maxAvailableWidthPx <= padXPx * 2 + itemWidthPx)
            {
                rows = 1;
                colsPerRow = totalItems;
                return new Size(singleWidth, itemHeightPx + padYPx * 2);
            }

            int innerAvail = Math.Max(itemWidthPx, maxAvailableWidthPx - padXPx * 2);
            int maxCols = Math.Max(1, (innerAvail + gapPx) / (itemWidthPx + gapPx));
            rows = (totalItems + maxCols - 1) / maxCols;
            colsPerRow = (totalItems + rows - 1) / rows; // balance columns evenly across rows
            int finalW = padXPx * 2 + colsPerRow * itemWidthPx + Math.Max(0, colsPerRow - 1) * gapPx;
            int finalH = padYPx * 2 + rows * itemHeightPx + Math.Max(0, rows - 1) * gapPx;
            return new Size(finalW, finalH);
        }
    }

    /// <summary>
    /// Custom-painted rounded button with semantic hierarchy, focus ring, optional supersampled glyph,
    /// and live Dark/Light palette reactivity.
    /// </summary>
    internal sealed class ThemedButton : Control, IThemedControl
    {
        static readonly ToolTip tips = new ToolTip();

        EccentricPalette palette = EccentricUiTheme.Current;
        ButtonVariant variant = ButtonVariant.Secondary;
        string glyphName;
        int glyphSize = 18;
        bool hovering;
        bool pressing;
        bool toggled;

        public ThemedButton(string text, ButtonVariant variant)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            TabStop = true;
            Text = text ?? "";
            this.variant = variant;
            Cursor = Cursors.Hand;
            Font = DpiLayout.UiFont(1.0f, 12f, variant == ButtonVariant.Primary || variant == ButtonVariant.Danger);
        }

        public ButtonVariant Variant { get { return variant; } set { variant = value; Invalidate(); } }
        public string GlyphName { get { return glyphName; } set { glyphName = value; Invalidate(); } }
        public int GlyphSize { get { return glyphSize; } set { glyphSize = value; Invalidate(); } }
        public bool Toggled { get { return toggled; } set { if (toggled != value) { toggled = value; Invalidate(); } } }
        public string Hint { get { return tips.GetToolTip(this); } set { tips.SetToolTip(this, value ?? ""); } }

        public void ApplyPalette(EccentricPalette p)
        {
            palette = p ?? EccentricUiTheme.Current;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hovering = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovering = false; pressing = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { pressing = true; Focus(); Invalidate(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e) { pressing = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            EccentricPalette p = palette ?? EccentricUiTheme.Current;
            Rectangle r = new Rectangle(1, 1, Math.Max(1, Width - 2), Math.Max(1, Height - 2));
            int radius = Math.Max(4, Math.Min(8, Height / 5));

            Color bg;
            Color fg;
            Color border = Color.Empty;

            if (!Enabled)
            {
                bg = p.Charcoal;
                fg = p.Muted;
                border = p.Slate;
            }
            else if (variant == ButtonVariant.Primary || toggled)
            {
                bg = pressing ? p.Slate : (hovering ? p.GrapeLight : p.Grape);
                fg = p.AccentText;
                border = hovering ? p.Blush : p.Grape;
            }
            else if (variant == ButtonVariant.Danger)
            {
                bg = pressing ? p.DangerHover : (hovering ? p.DangerHover : p.Danger);
                fg = p.AccentText;
                border = p.DangerHover;
            }
            else if (variant == ButtonVariant.Success)
            {
                bg = pressing ? p.Slate : p.Success;
                fg = p.AccentText;
                border = p.Success;
            }
            else if (variant == ButtonVariant.Ghost)
            {
                bg = pressing ? p.Slate : (hovering ? p.Charcoal : Color.Empty);
                fg = p.Lavender;
                border = hovering ? p.Slate : Color.Empty;
            }
            else
            {
                bg = pressing ? p.Slate : (hovering ? (p.IsLight ? p.Slate : p.Surface) : p.Charcoal);
                fg = p.Lavender;
                border = p.Slate;
            }

            if (!bg.IsEmpty) Theme.FillRounded(g, r, radius, bg);
            if (!border.IsEmpty) Theme.DrawRounded(g, r, radius, border);

            if (Focused && ShowFocusCues)
                Theme.DrawRounded(g, new Rectangle(0, 0, Width, Height), radius + 1, p.FocusRing);

            Bitmap icon = !string.IsNullOrEmpty(glyphName) ? EccentricAssets.Glyph(glyphName, glyphSize, fg) : null;
            if (icon != null && string.IsNullOrEmpty(Text))
            {
                g.DrawImage(icon, (Width - icon.Width) / 2, (Height - icon.Height) / 2, icon.Width, icon.Height);
            }
            else if (icon != null)
            {
                int pad = Math.Max(6, Height / 4);
                int ix = pad;
                int iy = (Height - icon.Height) / 2;
                g.DrawImage(icon, ix, iy, icon.Width, icon.Height);
                Rectangle tr = new Rectangle(ix + icon.Width + 4, 0, Math.Max(1, Width - ix - icon.Width - pad - 4), Height);
                TextRenderer.DrawText(g, Text, Font, tr, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            else
            {
                TextRenderer.DrawText(g, Text, Font, r, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }
    }

    /// <summary>
    /// Modern owner-drawn tab strip + page container replacing glaring Win32 TabControl chrome
    /// across Dark and Light modes with keyboard arrow navigation.
    /// </summary>
    internal sealed class ThemedTabStrip : Panel, IThemedControl
    {
        readonly Panel headerBar = new Panel();
        readonly Panel bodyHost = new Panel();
        readonly List<string> titles = new List<string>();
        readonly List<Panel> pages = new List<Panel>();
        readonly List<Rectangle> tabRects = new List<Rectangle>();
        EccentricPalette palette = EccentricUiTheme.Current;
        float scale = 1.0f;
        int selectedIndex = 0;
        int hoverIndex = -1;

        public event EventHandler SelectedIndexChanged;

        public ThemedTabStrip(float dpiScale)
        {
            scale = dpiScale > 0.5f ? dpiScale : 1.0f;
            headerBar.Dock = DockStyle.Top;
            headerBar.Height = DpiLayout.S(38, scale);
            headerBar.Cursor = Cursors.Hand;
            headerBar.Paint += PaintHeader;
            headerBar.MouseMove += OnHeaderMouseMove;
            headerBar.MouseLeave += delegate { hoverIndex = -1; headerBar.Invalidate(); };
            headerBar.MouseDown += OnHeaderMouseDown;
            headerBar.Resize += delegate { RecalcTabRects(); headerBar.Invalidate(); };

            bodyHost.Dock = DockStyle.Fill;
            bodyHost.Padding = new Padding(DpiLayout.S(10, scale));

            Controls.Add(bodyHost);
            Controls.Add(headerBar);
            ApplyPalette(EccentricUiTheme.Current);
        }

        public int SelectedIndex
        {
            get { return selectedIndex; }
            set
            {
                if (value < 0 || value >= pages.Count) return;
                selectedIndex = value;
                SyncVisibility();
                headerBar.Invalidate();
                if (SelectedIndexChanged != null) SelectedIndexChanged(this, EventArgs.Empty);
            }
        }

        public int TabCount { get { return pages.Count; } }

        public Panel AddPage(string title)
        {
            Panel page = new Panel();
            page.Dock = DockStyle.Fill;
            page.Visible = pages.Count == 0;
            page.BackColor = palette.Background;
            page.ForeColor = palette.Lavender;
            titles.Add(title ?? ("Tab " + (pages.Count + 1)));
            pages.Add(page);
            bodyHost.Controls.Add(page);
            RecalcTabRects();
            headerBar.Invalidate();
            return page;
        }

        public void ApplyPalette(EccentricPalette p)
        {
            palette = p ?? EccentricUiTheme.Current;
            BackColor = palette.Background;
            headerBar.BackColor = palette.Surface;
            bodyHost.BackColor = palette.Background;
            for (int i = 0; i < pages.Count; i++)
            {
                pages[i].BackColor = palette.Background;
                pages[i].ForeColor = palette.Lavender;
            }
            headerBar.Invalidate();
        }

        void SyncVisibility()
        {
            for (int i = 0; i < pages.Count; i++)
                pages[i].Visible = (i == selectedIndex);
        }

        void RecalcTabRects()
        {
            tabRects.Clear();
            Font f = DpiLayout.UiFont(scale, 12.5f, true);
            int x = DpiLayout.S(10, scale);
            int h = headerBar.Height;
            int padX = DpiLayout.S(14, scale);
            int gap = DpiLayout.S(4, scale);
            for (int i = 0; i < titles.Count; i++)
            {
                Size sz = TextRenderer.MeasureText(titles[i], f);
                int w = Math.Max(DpiLayout.S(64, scale), sz.Width + padX * 2);
                tabRects.Add(new Rectangle(x, DpiLayout.S(4, scale), w, h - DpiLayout.S(8, scale)));
                x += w + gap;
            }
        }

        void OnHeaderMouseMove(object sender, MouseEventArgs e)
        {
            int idx = -1;
            for (int i = 0; i < tabRects.Count; i++)
            {
                if (tabRects[i].Contains(e.Location)) { idx = i; break; }
            }
            if (idx != hoverIndex)
            {
                hoverIndex = idx;
                headerBar.Invalidate();
            }
        }

        void OnHeaderMouseDown(object sender, MouseEventArgs e)
        {
            for (int i = 0; i < tabRects.Count; i++)
            {
                if (tabRects[i].Contains(e.Location))
                {
                    SelectedIndex = i;
                    return;
                }
            }
        }

        void PaintHeader(object sender, PaintEventArgs e)
        {
            if (tabRects.Count != titles.Count) RecalcTabRects();
            Graphics g = e.Graphics;
            EccentricPalette p = palette ?? EccentricUiTheme.Current;
            g.Clear(p.Surface);

            using (Pen div = new Pen(p.Slate))
                g.DrawLine(div, 0, headerBar.Height - 1, headerBar.Width, headerBar.Height - 1);

            Font fActive = DpiLayout.UiFont(scale, 12.5f, true);
            Font fNorm = DpiLayout.UiFont(scale, 12.5f, false);
            int barH = Math.Max(2, DpiLayout.S(3, scale));

            for (int i = 0; i < titles.Count; i++)
            {
                Rectangle r = tabRects[i];
                bool active = (i == selectedIndex);
                bool hover = (i == hoverIndex);
                if (active)
                {
                    Theme.FillRounded(g, r, DpiLayout.S(5, scale), p.Background);
                    using (SolidBrush acc = new SolidBrush(p.Grape))
                        g.FillRectangle(acc, r.X + DpiLayout.S(8, scale), headerBar.Height - barH, Math.Max(8, r.Width - DpiLayout.S(16, scale)), barH);
                }
                else if (hover)
                {
                    Theme.FillRounded(g, r, DpiLayout.S(5, scale), p.Charcoal);
                }

                Color fg = active ? p.Lavender : (hover ? p.Lavender : p.Muted);
                TextRenderer.DrawText(g, titles[i], active ? fActive : fNorm, r, fg,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>
    /// Double-buffered image preview canvas with theme-aware alpha checkerboard backdrop and clean empty-state card.
    /// </summary>
    internal sealed class CheckerboardPreviewBox : Control, IThemedControl
    {
        EccentricPalette palette = EccentricUiTheme.Current;
        Bitmap image;
        string emptyTitle = "No preview yet";
        string emptyHint = "Add one or more images to preview framing, transparency, shadows, and collage layout.";
        float scale = 1.0f;

        public CheckerboardPreviewBox(float dpiScale)
        {
            scale = dpiScale > 0.5f ? dpiScale : 1.0f;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        public Bitmap Image { get { return image; } set { image = value; Invalidate(); } }
        public string EmptyTitle { get { return emptyTitle; } set { emptyTitle = value ?? ""; Invalidate(); } }
        public string EmptyHint { get { return emptyHint; } set { emptyHint = value ?? ""; Invalidate(); } }

        public void ApplyPalette(EccentricPalette p)
        {
            palette = p ?? EccentricUiTheme.Current;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            EccentricPalette p = palette ?? EccentricUiTheme.Current;
            int cell = Math.Max(6, DpiLayout.S(10, scale));

            using (SolidBrush a = new SolidBrush(p.CheckerA))
            using (SolidBrush b = new SolidBrush(p.CheckerB))
            {
                for (int y = 0; y < Height; y += cell)
                {
                    int row = y / cell;
                    for (int x = 0; x < Width; x += cell)
                    {
                        bool alt = ((row + (x / cell)) & 1) == 1;
                        g.FillRectangle(alt ? b : a, x, y, cell, cell);
                    }
                }
            }

            if (image != null && image.Width > 0 && image.Height > 0)
            {
                int pad = DpiLayout.S(16, scale);
                int availW = Math.Max(1, Width - pad * 2);
                int availH = Math.Max(1, Height - pad * 2);
                float ratio = Math.Min((float)availW / image.Width, (float)availH / image.Height);
                if (ratio > 1f) ratio = 1f;
                int dw = Math.Max(1, (int)Math.Round(image.Width * ratio));
                int dh = Math.Max(1, (int)Math.Round(image.Height * ratio));
                int dx = (Width - dw) / 2;
                int dy = (Height - dh) / 2;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(image, new Rectangle(dx, dy, dw, dh));
                using (Pen border = new Pen(p.Slate))
                    g.DrawRectangle(border, dx - 1, dy - 1, dw + 1, dh + 1);
            }
            else
            {
                int cw = Math.Min(Width - DpiLayout.S(32, scale), DpiLayout.S(380, scale));
                int ch = DpiLayout.S(96, scale);
                Rectangle card = new Rectangle((Width - cw) / 2, (Height - ch) / 2, Math.Max(80, cw), ch);
                Theme.FillRounded(g, card, DpiLayout.S(8, scale), p.Surface);
                Theme.DrawRounded(g, card, DpiLayout.S(8, scale), p.Slate);
                Rectangle tr = new Rectangle(card.X + DpiLayout.S(14, scale), card.Y + DpiLayout.S(14, scale), card.Width - DpiLayout.S(28, scale), DpiLayout.S(24, scale));
                Rectangle hr = new Rectangle(card.X + DpiLayout.S(14, scale), card.Y + DpiLayout.S(40, scale), card.Width - DpiLayout.S(28, scale), DpiLayout.S(46, scale));
                TextRenderer.DrawText(g, emptyTitle, DpiLayout.UiFont(scale, 13f, true), tr, p.Lavender, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, emptyHint, DpiLayout.UiFont(scale, 11.5f, false), hr, p.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
        }
    }

    /// <summary>
    /// Compact continuous track slider (ANN-12 continuous width & opacity, DPI-scaled, theme-reactive).
    /// </summary>
    internal sealed class ThemedSlider : Control, IThemedControl
    {
        EccentricPalette palette = EccentricUiTheme.Current;
        int min = 1;
        int max = 24;
        int val = 4;
        bool dragging;
        bool hovering;

        public event EventHandler ValueChanged;

        public ThemedSlider(int minimum, int maximum, int initialValue)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.Selectable, true);
            TabStop = true;
            Cursor = Cursors.Hand;
            min = minimum;
            max = Math.Max(minimum + 1, maximum);
            val = Math.Max(min, Math.Min(max, initialValue));
            Size = new Size(92, 22);
        }

        public int Minimum { get { return min; } set { min = value; if (max <= min) max = min + 1; Value = val; } }
        public int Maximum { get { return max; } set { max = Math.Max(min + 1, value); Value = val; } }

        public int Value
        {
            get { return val; }
            set
            {
                int clamped = Math.Max(min, Math.Min(max, value));
                if (clamped != val)
                {
                    val = clamped;
                    Invalidate();
                    if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
                }
            }
        }

        public void ApplyPalette(EccentricPalette p)
        {
            palette = p ?? EccentricUiTheme.Current;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hovering = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovering = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                dragging = true;
                Focus();
                SetFromX(e.X);
            }
            base.OnMouseDown(e);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging) SetFromX(e.X);
            base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e) { dragging = false; Invalidate(); base.OnMouseUp(e); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) { Value = val - 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) { Value = val + 1; e.Handled = true; }
            base.OnKeyDown(e);
        }

        void SetFromX(int x)
        {
            int pad = 7;
            int span = Math.Max(1, Width - pad * 2);
            double t = Math.Max(0.0, Math.Min(1.0, (x - pad) / (double)span));
            Value = min + (int)Math.Round(t * (max - min));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            EccentricPalette p = palette ?? EccentricUiTheme.Current;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int pad = 7;
            int cy = Height / 2;
            int trackH = 4;
            int span = Math.Max(1, Width - pad * 2);
            float t = (float)(val - min) / (float)(max - min);
            int tx = pad + (int)Math.Round(t * span);

            Theme.FillRounded(g, new Rectangle(pad, cy - trackH / 2, span, trackH), 2, p.Slate);
            if (tx > pad)
                Theme.FillRounded(g, new Rectangle(pad, cy - trackH / 2, tx - pad, trackH), 2, p.Grape);

            int r = dragging || hovering ? 6 : 5;
            using (SolidBrush tb = new SolidBrush(dragging ? p.Blush : p.Lavender))
                g.FillEllipse(tb, tx - r, cy - r, r * 2, r * 2);
            using (Pen tp = new Pen(p.Grape, 1.5f))
                g.DrawEllipse(tp, tx - r, cy - r, r * 2, r * 2);
        }
    }

    /// <summary>
    /// Rounded semantic status pill with optional live indicator dot (REC, READY, CAP-06 mode, etc.).
    /// </summary>
    internal sealed class StatusBadge : Control, IThemedControl
    {
        EccentricPalette palette = EccentricUiTheme.Current;
        BadgeTone tone = BadgeTone.Neutral;
        bool showDot;

        public StatusBadge(string text, BadgeTone tone, bool showDot)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = text ?? "";
            this.tone = tone;
            this.showDot = showDot;
            Font = DpiLayout.UiFont(1.0f, 11.5f, true);
        }

        public BadgeTone Tone { get { return tone; } set { tone = value; Invalidate(); } }
        public bool ShowDot { get { return showDot; } set { showDot = value; Invalidate(); } }

        public void ApplyPalette(EccentricPalette p)
        {
            palette = p ?? EccentricUiTheme.Current;
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            EccentricPalette p = palette ?? EccentricUiTheme.Current;
            Rectangle r = new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            Color bg, fg, dot;
            switch (tone)
            {
                case BadgeTone.Accent: bg = p.Grape; fg = p.AccentText; dot = p.Blush; break;
                case BadgeTone.Danger: bg = p.Danger; fg = p.AccentText; dot = Color.White; break;
                case BadgeTone.Success: bg = p.Success; fg = p.AccentText; dot = Color.White; break;
                case BadgeTone.Warning: bg = p.Charcoal; fg = p.Warning; dot = p.Warning; break;
                default: bg = p.Charcoal; fg = p.Lavender; dot = p.Muted; break;
            }
            int rad = Math.Max(4, r.Height / 2);
            Theme.FillRounded(g, r, rad, bg);
            Theme.DrawRounded(g, r, rad, tone == BadgeTone.Neutral || tone == BadgeTone.Warning ? p.Slate : bg);

            int left = 10;
            if (showDot)
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                int ds = 7;
                using (SolidBrush db = new SolidBrush(dot))
                    g.FillEllipse(db, left, (Height - ds) / 2, ds, ds);
                left += ds + 6;
            }
            Rectangle tr = new Rectangle(left, 0, Math.Max(1, Width - left - 8), Height);
            TextRenderer.DrawText(g, Text, Font, tr, fg, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>
    /// Actionable empty-state / unprovisioned-pack guidance callout banner.
    /// </summary>
    internal sealed class EmptyStateBanner : Control, IThemedControl
    {
        EccentricPalette palette = EccentricUiTheme.Current;
        string title = "";
        string detail = "";
        float scale = 1.0f;

        public EmptyStateBanner(string title, string detail, float dpiScale)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            this.title = title ?? "";
            this.detail = detail ?? "";
            this.scale = dpiScale > 0.5f ? dpiScale : 1.0f;
        }

        public string Title { get { return title; } set { title = value ?? ""; Invalidate(); } }
        public string Detail { get { return detail; } set { detail = value ?? ""; Invalidate(); } }

        public void ApplyPalette(EccentricPalette p)
        {
            palette = p ?? EccentricUiTheme.Current;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            EccentricPalette p = palette ?? EccentricUiTheme.Current;
            Rectangle r = new Rectangle(1, 1, Math.Max(1, Width - 2), Math.Max(1, Height - 2));
            Theme.FillRounded(g, r, DpiLayout.S(6, scale), p.Surface);
            Theme.DrawRounded(g, r, DpiLayout.S(6, scale), p.Slate);
            // Left grape accent strip
            using (SolidBrush bar = new SolidBrush(p.Grape))
                g.FillRectangle(bar, r.X + 2, r.Y + DpiLayout.S(6, scale), DpiLayout.S(3, scale), Math.Max(8, r.Height - DpiLayout.S(12, scale)));

            int padL = DpiLayout.S(14, scale);
            Rectangle tr = new Rectangle(padL, DpiLayout.S(6, scale), Math.Max(1, Width - padL - DpiLayout.S(10, scale)), DpiLayout.S(20, scale));
            Rectangle dr = new Rectangle(padL, DpiLayout.S(26, scale), Math.Max(1, Width - padL - DpiLayout.S(10, scale)), Math.Max(16, Height - DpiLayout.S(32, scale)));
            TextRenderer.DrawText(g, title, DpiLayout.UiFont(scale, 12f, true), tr, p.Lavender, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, detail, DpiLayout.UiFont(scale, 11.5f, false), dr, p.Muted, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
    }
}
