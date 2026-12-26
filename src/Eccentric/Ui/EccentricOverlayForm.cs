using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    public sealed class CaptureCompletedEventArgs : EventArgs
    {
        public Bitmap Image { get; set; }
        public string SavedPath { get; set; }
        public bool CopiedToClipboard { get; set; }
        public bool ContainsRedactions { get; set; }
        public bool PinRequested { get; set; }
    }

    /// <summary>
    /// Full-screen interactive capture overlay for DisplayShot Eccentric.
    /// Reuses SharedUi rendering/controls and Common geometry/path/identity primitives,
    /// structured cleanly for M2-M7 extensions without coupling to Basic.
    /// </summary>
    internal sealed partial class EccentricOverlayForm : Form
    {
        internal static readonly Color LineDark = Theme.Grape;
        internal static readonly Color LineLight = Theme.Blush;

        const int DimAlpha = 140;
        const int AntsDash = 6, AntsInterval = 50;

        readonly Rectangle desktop;
        readonly GdiSurface pristine;
        readonly GdiSurface dimmed;
        readonly WindowList windows;

        enum Mode { Hover, Selected }
        Mode mode = Mode.Hover;

        Rectangle hoverRect;
        Rectangle frontRect;
        int antsPhase;
        DateTime antsLast = DateTime.MinValue;
        Point lastHoverPoint = new Point(int.MinValue, int.MinValue);
        readonly System.Windows.Forms.Timer hoverTimer = new System.Windows.Forms.Timer();

        HintForm hint;
        DateTime hintShownAt;

        // Selection / move / resize / magnifier state
        float magScale = 1f;
        int M(float v) { return (int)Math.Round(v * magScale); }

        bool selecting;
        bool drewNew;
        Point anchor;
        Point dragPoint;
        bool moving;
        Point dragLast;
        int resizeMode;
        int selL, selT, selR, selB;
        DateTime lastPressMove;
        bool handlesEnabled = true;
        bool subPanelBeforeResize;

        GdiSurface front;

        bool magnifierVisible;
        Point magPoint;
        Rectangle magRect;

        // Toolbar state
        sealed class ToolbarItem
        {
            public string Id, Label, Glyph;
            public int Group, DesignWidth;
            public Control Control;
            public int X, Y;
            public bool Visible;
        }

        float uiScale = 1f;
        int S(float v) { return (int)Math.Round(v * uiScale); }

        BufferedPanel toolbar;
        ImageButton btnRect, btnOval, btnLine, btnArrow, btnBrush, btnText, btnPixelate;
        ImageButton btnHighlight, btnStep, btnRedact, btnPin, btnMore, btnUndo, btnExit, btnCopy, btnSaveAs, btnGear;
        SaveButton btnQuickSave;
        readonly List<ToolbarItem> toolbarItems = new List<ToolbarItem>();
        readonly List<Point> dividers = new List<Point>();
        ToolbarItem readout;
        ContextMenuStrip gearMenu;
        ContextMenuStrip moreToolsMenu;
        ToolStripMenuItem miCopyOnSave, miBackground, miStartup;
        Point toolbarAnchor;
        int quickSaveSequence;

        // Annotation tools state
        internal enum Tool
        {
            None = 6,
            Rectangle = 1,
            Oval = 2,
            Brush = 3,
            Text = 4,
            Line = 5,
            Arrow = 7,
            Pixelate = 8,
            Highlight = 9,
            Step = 10,
            Spotlight = 11,
            Redact = 12,
            Blur = 13,
            Eraser = 14,
            Select = 15,
            TextCapsule = 16,
            Eyedropper = 17
        }

        static readonly Color DefaultColor = Color.FromArgb(0xED, 0x1C, 0x24);
        static readonly int[] SwatchRgb =
        {
            0x7F7F7F, 0x880015, 0xED1C24, 0xFFF200, 0x22B14C, 0x00A2E8, 0x3F48CC, 0xA349A4,
            0xFFFFFF, 0xB97A57, 0xFFAEC9, 0xEFE4B0, 0xB5E61D, 0x99D9EA, 0x7092BE, 0xC8BFE7
        };
        static readonly int[] FontSizes = { 8, 9, 10, 11, 12, 14, 16, 18, 20, 22, 24, 26, 28, 36, 48, 72 };
        static readonly int[] PenWidths = { 1, 4, 8 };
        static readonly int[] PixelBlocks = { 6, 10, 16 };

        sealed class Record
        {
            public Tool Kind;
            public Point P1, P2;
            public AnnotationTextBox TextBox;
        }

        Tool tool = Tool.None;
        bool drawMode;
        bool annotated;
        int penWidth = 1;
        int toolOpacityPct = 100;
        int pixelLevel = 1;
        Color shapeColor = DefaultColor, textColor = DefaultColor;
        int fontSize = 8;
        bool textEditing;
        bool textToolArmed;
        bool textToolSelected;
        readonly bool[] panelToggle = new bool[20];
        bool mouseDrawing;
        Point drawStart;
        DateTime lastRubberBand = DateTime.MinValue;

        GdiSurface pristineFront;
        GdiSurface committedFront;
        EccentricDocument eccentricDoc;
        bool lastRenderContainsRedactions;
        readonly List<Point> activeStrokePoints = new List<Point>();
        string selectedObjectId;
        bool movingSelectedObj;
        bool resizingSelectedObj;
        Point objDragStart;
        Point objDragLast;
        Rectangle objOrigRect;
        string eyedropperToastText;
        DateTime eyedropperToastUntil = DateTime.MinValue;

        readonly List<Record> records = new List<Record>();
        readonly List<Record> redoStack = new List<Record>();
        readonly List<AnnotationTextBox> textBoxes = new List<AnnotationTextBox>();
        AnnotationTextBox currentText;

        BufferedPanel subPanel;
        ImageButton[] penButtons;
        Panel colorPreview;
        readonly List<SwatchButton> swatches = new List<SwatchButton>();
        SizePicker fontCombo;
        ThemedSlider widthSlider;
        ThemedSlider opacitySlider;
        Label lblWidthVal;
        Label lblOpacityVal;
        readonly EventHandler onThemeChanged;

        AnnotationTextBox ActiveTextBox { get { return textEditing ? currentText : null; } }

        public event EventHandler<CaptureCompletedEventArgs> CaptureCompleted;
        public Action<Bitmap> OnHandoffAccept;
        public Action OnHandoffCancel;
        public Action<Rectangle> OnRegionSelected;
        bool handoffAccepted;
        Rectangle? preselectedScreenRect;

        // CAP-06: bounded Window / Control / Off hover boundary cycling
        BoundaryDetectionMode boundaryMode = BoundaryDetectionMode.ControlAware;
        readonly WindowBoundaryCycler boundaryCycler = new WindowBoundaryCycler();
        List<WindowBoundaryNode> boundaryNodes = new List<WindowBoundaryNode>();
        bool boundaryNodesEnumerated;

        public EccentricOverlayForm(Bitmap capture, Rectangle desktop, WindowList windows)
            : this(GdiSurface.FromBitmap(capture), desktop, windows)
        {
        }

        public EccentricOverlayForm(GdiSurface captured, Rectangle desktop, WindowList windows)
        {
            this.desktop = desktop;
            this.windows = windows;
            pristine = captured;
            dimmed = BuildDimmed(pristine);

            LoadInitialToolPreferences();

            Text = EccentricProgram.OverlayTitle;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            Bounds = desktop;
            KeyPreview = true;
            BackColor = Color.Black;
            Cursor = Cursors.Default;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);

            hoverTimer.Interval = AntsInterval;
            hoverTimer.Tick += delegate { TimerTick(); };
            InitControls();

            onThemeChanged = delegate { ApplyOverlayTheme(); };
            EccentricUiTheme.ThemeChanged += onThemeChanged;
            ApplyOverlayTheme();
        }

        public static EccentricOverlayForm CreateForEdit(Bitmap sourceImage)
        {
            if (sourceImage == null) throw new ArgumentNullException("sourceImage");
            Rectangle mon = Screen.FromPoint(Cursor.Position).Bounds;
            int w = Math.Max(mon.Width, sourceImage.Width + 80);
            int h = Math.Max(mon.Height, sourceImage.Height + 80);
            Rectangle canvasBounds = new Rectangle(mon.X, mon.Y, w, h);

            using (Bitmap backdrop = new Bitmap(w, h, PixelFormat.Format32bppArgb))
            {
                int ox = Math.Max(0, (w - sourceImage.Width) / 2);
                int oy = Math.Max(0, (h - sourceImage.Height) / 2);
                using (Graphics g = Graphics.FromImage(backdrop))
                {
                    g.Clear(Color.FromArgb(255, 24, 26, 32));
                    g.DrawImage(sourceImage, new Rectangle(ox, oy, sourceImage.Width, sourceImage.Height));
                }

                EccentricOverlayForm form = new EccentricOverlayForm(backdrop, canvasBounds, new WindowList(canvasBounds));
                form.SetPreselectedScreenRect(new Rectangle(canvasBounds.X + ox, canvasBounds.Y + oy, sourceImage.Width, sourceImage.Height));
                return form;
            }
        }

        public void SetPreselectedScreenRect(Rectangle screenRect)
        {
            preselectedScreenRect = screenRect;
        }

        static string ToolSettingsKey(Tool t)
        {
            switch (t)
            {
                case Tool.Rectangle: return "rect";
                case Tool.Oval: return "oval";
                case Tool.Line: return "line";
                case Tool.Arrow: return "arrow";
                case Tool.Brush: return "brush";
                case Tool.Text: return "text";
                case Tool.Pixelate: return "pixelate";
                case Tool.Highlight: return "highlight";
                case Tool.Step: return "step";
                case Tool.Spotlight: return "spotlight";
                case Tool.Redact: return "redact";
                case Tool.Blur: return "blur";
                case Tool.TextCapsule: return "textcapsule";
                default: return null;
            }
        }

        void LoadInitialToolPreferences()
        {
            EccentricSettings cfg = EccentricSettings.Current;
            int rgb = cfg.LastColorRgb;
            shapeColor = Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            textColor = shapeColor;
            int pw = cfg.LastPenWidth;
            penWidth = Array.IndexOf(PenWidths, pw) >= 0 ? pw : PenWidths[0];
            pixelLevel = 1;
        }

        void LoadPreferencesForTool(Tool t)
        {
            string key = ToolSettingsKey(t);
            if (string.IsNullOrEmpty(key)) return;

            EccentricSettings cfg = EccentricSettings.Current;
            int rgb = cfg.GetColorForTool(key);
            Color c = Color.FromArgb((rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
            if (t == Tool.Text)
            {
                textColor = c;
            }
            else if (t != Tool.Pixelate)
            {
                shapeColor = c;
            }

            int w = cfg.GetWidthForTool(key);
            if (t == Tool.Pixelate)
            {
                int idx = Array.IndexOf(PixelBlocks, w);
                if (idx >= 0) pixelLevel = idx;
            }
            else if (t != Tool.Text)
            {
                int idx = Array.IndexOf(PenWidths, w);
                if (idx >= 0) penWidth = PenWidths[idx];
            }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW;
                return cp;
            }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Bounds = desktop;
            EccentricProgram.ForceForeground(Handle);
            hoverTimer.Start();
            if (preselectedScreenRect.HasValue)
            {
                Rectangle local = preselectedScreenRect.Value;
                local.Offset(-desktop.X, -desktop.Y);
                local.Intersect(ClientRectangle);
                if (local.Width > 0 && local.Height > 0)
                {
                    hoverRect = local;
                    frontRect = local;
                    EndSelection();
                    return;
                }
            }
            HoverTick();
            ShowHintIfFirstRun();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EccentricUiTheme.ThemeChanged -= onThemeChanged;
            hoverTimer.Stop();
            CloseHint();
            DisposeTools();
            pristine.Dispose();
            dimmed.Dispose();
            if (front != null) front.Dispose();
            if (!handoffAccepted && OnHandoffCancel != null)
            {
                OnHandoffCancel();
            }
            base.OnFormClosed(e);
        }

        void ApplyOverlayTheme()
        {
            EccentricPalette p = EccentricUiTheme.Current;
            if (toolbar != null)
            {
                toolbar.BackColor = p.Background;
                LayoutToolbar(false);
                toolbar.Invalidate();
            }
            if (subPanel != null)
            {
                subPanel.BackColor = p.Background;
                EccentricUiTheme.ApplyTree(subPanel, p);
                subPanel.Invalidate();
            }
            if (gearMenu != null) gearMenu.Renderer = EccentricUiTheme.CreateMenuRenderer(p);
            if (moreToolsMenu != null) moreToolsMenu.Renderer = EccentricUiTheme.CreateMenuRenderer(p);
            Invalidate();
        }

        static GdiSurface BuildDimmed(GdiSurface src)
        {
            GdiSurface d = new GdiSurface(src.Width, src.Height);
            Gdi.FillRect(d.Hdc, new Rectangle(0, 0, d.Width, d.Height), Color.Black);
            BLENDFUNCTION bf = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = DimAlpha, AlphaFormat = 0 };
            AlphaBlend(d.Hdc, 0, 0, d.Width, d.Height, src.Hdc, 0, 0, src.Width, src.Height, bf);
            return d;
        }

        // ------------------------------------------------------------------------------------------
        // Hover mode

        void TimerTick()
        {
            if (hint != null && (DateTime.Now - hintShownAt).TotalSeconds > 6) CloseHint();
            if (selecting || moving)
            {
                if ((DateTime.Now - lastPressMove).TotalMilliseconds > AntsInterval) StepAnts();
                return;
            }
            if (mode == Mode.Hover) HoverTick();
        }

        void HoverTick()
        {
            if (mode != Mode.Hover || selecting) return;
            if (GetForegroundWindow() != Handle)
            {
                EccentricProgram.ForceForeground(Handle);
                if (hint != null) hint.KeepOnTop();
            }
            Point p = PointToClient(Cursor.Position);
            if (p == lastHoverPoint) return;
            lastHoverPoint = p;
            if (!ClientRectangle.Contains(p)) p = Point.Empty;

            Rectangle b;
            if (boundaryMode == BoundaryDetectionMode.Off)
            {
                b = Rectangle.Empty;
            }
            else
            {
                if (!boundaryNodesEnumerated)
                {
                    boundaryNodesEnumerated = true;
                    boundaryNodes = WindowBoundaryCycler.EnumerateWin32Boundaries(IntRect.FromDrawingRectangle(desktop));
                }
                List<WindowBoundaryNode> hits = boundaryCycler.FindCandidatesAtPoint(
                    boundaryNodes,
                    desktop.X + p.X,
                    desktop.Y + p.Y,
                    boundaryMode);
                if (hits.Count > 0 && !boundaryCycler.CurrentRect.IsEmpty)
                {
                    IntRect r = boundaryCycler.CurrentRect;
                    b = new Rectangle(r.X - desktop.X, r.Y - desktop.Y, r.Width, r.Height);
                }
                else
                {
                    b = windows.HitTest(p);
                }
            }
            b.Intersect(ClientRectangle);
            if (b != hoverRect)
            {
                Invalidate(Rectangle.Inflate(hoverRect, 2, 2));
                hoverRect = b;
                frontRect = b;
                Invalidate(Rectangle.Inflate(hoverRect, 2, 2));
            }
            MoveMagnifier(p);
            StepAnts();
            MoveHint();
        }

        void ApplyHoverBoundaryRect(IntRect screenRect)
        {
            if (screenRect.IsEmpty) return;
            Rectangle b = new Rectangle(screenRect.X - desktop.X, screenRect.Y - desktop.Y, screenRect.Width, screenRect.Height);
            b.Intersect(ClientRectangle);
            if (b != hoverRect)
            {
                Invalidate(Rectangle.Inflate(hoverRect, 2, 2));
                hoverRect = b;
                frontRect = b;
                Invalidate(Rectangle.Inflate(hoverRect, 2, 2));
            }
        }

        void CycleBoundaryDetectionMode()
        {
            if (boundaryMode == BoundaryDetectionMode.ControlAware) boundaryMode = BoundaryDetectionMode.WindowOnly;
            else if (boundaryMode == BoundaryDetectionMode.WindowOnly) boundaryMode = BoundaryDetectionMode.Off;
            else boundaryMode = BoundaryDetectionMode.ControlAware;
            lastHoverPoint = new Point(int.MinValue, int.MinValue);
            HoverTick();
        }

        void StepAnts()
        {
            if ((DateTime.Now - antsLast).TotalMilliseconds <= AntsInterval) return;
            antsPhase = antsPhase < 7 ? antsPhase + 2 : 0;
            antsLast = DateTime.Now;
            InvalidateFrame(frontRect);
        }

        void InvalidateFrame(Rectangle r)
        {
            if (r.IsEmpty) return;
            Rectangle o = Rectangle.Inflate(r, 8, 8);
            Invalidate(new Rectangle(o.Left, o.Top, o.Width, 16));
            Invalidate(new Rectangle(o.Left, o.Bottom - 16, o.Width, 16));
            Invalidate(new Rectangle(o.Left, o.Top, 16, o.Height));
            Invalidate(new Rectangle(o.Right - 16, o.Top, 16, o.Height));
        }

        void ShowHintIfFirstRun()
        {
            if (EccentricSettings.Current.SelectionHintDone) return;
            hint = new HintForm();
            hintShownAt = DateTime.Now;
            hint.FollowCursor(Cursor.Position);
        }

        void MoveHint()
        {
            if (hint == null) return;
            if ((DateTime.Now - hintShownAt).TotalSeconds > 6) { CloseHint(); return; }
            hint.FollowCursor(Cursor.Position);
        }

        void CloseHint()
        {
            if (hint == null) return;
            hint.Close();
            hint.Dispose();
            hint = null;
        }

        // ------------------------------------------------------------------------------------------
        // Painting

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle clip = e.ClipRectangle;
            IntPtr hdc = e.Graphics.GetHdc();
            try
            {
                dimmed.CopyTo(hdc, clip.X, clip.Y, clip.Width, clip.Height, clip.X, clip.Y);
                Rectangle f = Rectangle.Intersect(frontRect, clip);
                if (!f.IsEmpty)
                {
                    if (front != null && mode == Mode.Selected)
                        front.CopyTo(hdc, f.X, f.Y, f.Width, f.Height, f.X - frontRect.X, f.Y - frontRect.Y);
                    else
                        pristine.CopyTo(hdc, f.X, f.Y, f.Width, f.Height, f.X, f.Y);
                }
                if (mode == Mode.Hover && !selecting) PaintAnts(hdc, frontRect);
                else if (!frontRect.IsEmpty || selecting) PaintSelectionFrame(hdc);
                if (magnifierVisible) PaintMagnifier(hdc);
            }
            finally
            {
                e.Graphics.ReleaseHdc(hdc);
            }
            if (magnifierVisible) PaintMagnifierLabels(e.Graphics);
            if (mode == Mode.Hover && !selecting) PaintBoundaryModePill(e.Graphics);
            if (mode == Mode.Selected)
            {
                PaintSelectedObjectChrome(e.Graphics);
                PaintEyedropperNotice(e.Graphics);
            }
        }

        void PaintBoundaryModePill(Graphics g)
        {
            EccentricPalette p = EccentricUiTheme.Current;
            Point cur = PointToClient(Cursor.Position);
            Rectangle mon = MonitorClientBounds(cur);
            float scale = Native.MonitorScale(Cursor.Position);
            string modeLabel = boundaryMode == BoundaryDetectionMode.ControlAware
                ? "Boundary: Window + Control  \u00B7  Tab step  \u00B7  M mode"
                : (boundaryMode == BoundaryDetectionMode.WindowOnly
                    ? "Boundary: Window Only  \u00B7  M mode"
                    : "Boundary: Manual Drag  \u00B7  M mode");
            Font f = DpiLayout.UiFont(scale, 11.5f, true);
            Size sz = TextRenderer.MeasureText(modeLabel, f);
            int pw = sz.Width + DpiLayout.S(22, scale);
            int ph = sz.Height + DpiLayout.S(10, scale);
            Rectangle pill = new Rectangle(mon.X + (mon.Width - pw) / 2, mon.Y + DpiLayout.S(14, scale), pw, ph);
            Theme.FillRounded(g, pill, ph / 2, Color.FromArgb(228, p.Background.R, p.Background.G, p.Background.B));
            Theme.DrawRounded(g, pill, ph / 2, p.Grape);
            TextRenderer.DrawText(g, modeLabel, f, pill, p.Lavender,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }

        void PaintAnts(IntPtr hdc, Rectangle r)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            int W = r.Width, H = r.Height, p = antsPhase, d = AntsDash, ox = r.X, oy = r.Y;
            int save = Gdi.SaveDC(hdc);
            Gdi.IntersectClipRect(hdc, r.Left, r.Top, r.Right, r.Bottom);
            Gdi.FillRect(hdc, new Rectangle(ox, oy, W, 2), LineDark);
            Gdi.FillRect(hdc, new Rectangle(ox, oy + H - 2, W, 2), LineDark);
            Gdi.FillRect(hdc, new Rectangle(ox, oy, 2, H), LineDark);
            Gdi.FillRect(hdc, new Rectangle(ox + W - 2, oy, 2, H), LineDark);
            Gdi.WithPen(hdc, 2, LineLight, delegate
            {
                for (int x = p == 0 ? W : W - p; x > 0; x -= 2 * d) Gdi.Line(hdc, ox + x, oy + 1, ox + x - d, oy + 1);
                for (int y = p; H > y; y += 2 * d) Gdi.Line(hdc, ox + 1, oy + y, ox + 1, oy + y + d);
                for (int x = p; W > x; x += 2 * d) Gdi.Line(hdc, ox + x, oy + H - 1, ox + x + d, oy + H - 1);
                for (int y = H - p; y > 0; y -= 2 * d) Gdi.Line(hdc, ox + W - 1, oy + y, ox + W - 1, oy + y - d);
            });
            Gdi.RestoreDC(hdc, save);
        }

        // ------------------------------------------------------------------------------------------
        // Keyboard

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool typing = ActiveTextBox != null && ActiveTextBox.ContainsFocus;
            Keys key = keyData & Keys.KeyCode;
            bool shift = (keyData & Keys.Shift) != 0;
            switch (keyData)
            {
                case Keys.Escape:
                    Close();
                    return true;
                case Keys.Control | Keys.Z:
                    if (mode == Mode.Selected) Undo();
                    return true;
                case Keys.Control | Keys.Y:
                    if (typing) break;
                    Redo();
                    return true;
                case Keys.Control | Keys.C:
                    if (typing) break;
                    if (mode == Mode.Selected) Copy();
                    return true;
                case Keys.Control | Keys.Shift | Keys.C:
                    if (typing) break;
                    if (mode == Mode.Selected) CopyAsFile();
                    return true;
                case Keys.Control | Keys.Alt | Keys.C:
                    if (typing) break;
                    if (mode == Mode.Selected) CopyPngPath();
                    return true;
                case Keys.Control | Keys.S:
                    if (toolbar.Visible) QuickSave();
                    return true;
                case Keys.Control | Keys.Shift | Keys.S:
                    if (toolbar.Visible) SaveAs();
                    return true;
                case Keys.Delete:
                case Keys.Back:
                    if (!typing && mode == Mode.Selected && tool == Tool.Select && !string.IsNullOrEmpty(selectedObjectId))
                    {
                        DeleteSelectedObject();
                        return true;
                    }
                    break;
                case Keys.Tab:
                case Keys.Shift | Keys.Tab:
                    if (mode == Mode.Hover && !selecting && !moving && boundaryMode != BoundaryDetectionMode.Off && boundaryCycler.HasCandidates)
                    {
                        IntRect cycled = shift ? boundaryCycler.CyclePrev() : boundaryCycler.CycleNext();
                        ApplyHoverBoundaryRect(cycled);
                        return true;
                    }
                    break;
                case Keys.M:
                    if (mode == Mode.Hover && !selecting && !moving)
                    {
                        CycleBoundaryDetectionMode();
                        return true;
                    }
                    break;
                case Keys.Enter:
                    if (mode == Mode.Hover && !selecting && !moving)
                    {
                        BeginSelection(PointToClient(Cursor.Position));
                        EndSelection();
                        return true;
                    }
                    if (toolbar.Visible && !typing && (ActiveTextBox == null || !ActiveTextBox.Visible))
                    {
                        if (OnHandoffAccept != null) AcceptHandoff();
                        else QuickSave();
                        return true;
                    }
                    break;
            }
            if (!typing && mode == Mode.Selected && (keyData & (Keys.Control | Keys.Alt)) == 0 &&
                (key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down))
            {
                int step = shift ? 10 : 1;
                Nudge(key == Keys.Left ? -step : key == Keys.Right ? step : 0, key == Keys.Up ? -step : key == Keys.Down ? step : 0);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }


        [StructLayout(LayoutKind.Sequential)]
        struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();

        [DllImport("msimg32.dll")]
        static extern bool AlphaBlend(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, BLENDFUNCTION bf);
    }
}

namespace DisplayShot
{
    /// <summary>Double-buffered panel used by SharedUi notifications and Eccentric toolbar.</summary>
    internal class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
        }
    }
}
