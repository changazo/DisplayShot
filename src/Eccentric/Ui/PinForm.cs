using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    public sealed class PinForm : Form
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int ResizeEdgePx = 6;
        private const int MinPinWidth = 48;
        private const int MinPinHeight = 36;

        private readonly PinStateStore _store;
        private readonly PinManager _manager;
        private PinRecord _record;
        private Bitmap _displayBitmap;
        private string _loadedImagePath;
        private int _loadedDocRevision;
        private string _lazyLeasePath;

        private bool _hovering;
        private bool _draggingMove;
        private bool _draggingOlePending;
        private int _resizeHit;
        private Point _mouseDownScreen;
        private Rectangle _dragStartBounds;
        private bool _closingFromManager;
        private bool _clickThroughApplied;

        private readonly ContextMenuStrip _menu;
        private ToolStripMenuItem _miAdopt;
        private ToolStripMenuItem _miClickThrough;
        private ToolStripMenuItem _miAspectLock;
        private ToolStripMenuItem _miReAnnotate;
        private ToolStripMenuItem _miOcr;
        private ToolStripMenuItem _miOcrOverlay;
        private ToolStripMenuItem _miCopyOverlayText;

        // OCR-10: selectable word overlay mapped accurately into zoomed pin coordinates
        private bool _ocrOverlayActive;
        private List<OcrWordBox> _ocrWords = new List<OcrWordBox>();
        private readonly HashSet<int> _selectedOcrWordIndices = new HashSet<int>();
        private readonly EventHandler _onThemeChanged;

        public PinForm(PinStateStore store, PinManager manager, PinRecord initialRecord, Bitmap initialBitmap)
        {
            if (store == null) throw new ArgumentNullException("store");
            if (manager == null) throw new ArgumentNullException("manager");
            if (initialRecord == null) throw new ArgumentNullException("initialRecord");

            _store = store;
            _manager = manager;
            _record = initialRecord.Clone();
            _loadedDocRevision = initialRecord.DocumentRevision;
            _loadedImagePath = initialRecord.SourceArtifactPath;

            if (initialBitmap != null)
            {
                _displayBitmap = ImageFileCodec.CloneClean32bppArgb(initialBitmap);
            }
            else
            {
                ReloadBitmapFromRecord();
            }

            Text = "DisplayShot Pin " + (_record.PinId ?? "");
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = EccentricUiTheme.Current.Background;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
                true);

            _menu = BuildContextMenu();
            _onThemeChanged = delegate
            {
                BackColor = EccentricUiTheme.Current.Background;
                if (_menu != null) _menu.Renderer = EccentricUiTheme.CreateMenuRenderer(EccentricUiTheme.Current);
                Invalidate();
            };
            EccentricUiTheme.ThemeChanged += _onThemeChanged;

            ApplyBoundsFromRecord();
            ApplyOpacityFromRecord();
            _clickThroughApplied = _record.ClickThrough && _store.RecoveryRouteAvailable;
        }

        public string PinId
        {
            get { return _record.PinId; }
        }

        public PinRecord RecordSnapshot
        {
            get { return _record.Clone(); }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
                if (_record != null && _record.ClickThrough && _store != null && _store.RecoveryRouteAvailable)
                {
                    cp.ExStyle |= Native.WS_EX_TRANSPARENT;
                }
                return cp;
            }
        }

        public void ApplyRecord(PinRecord updated, Bitmap replacementBitmap)
        {
            if (updated == null) return;

            bool needReloadImage = replacementBitmap != null
                || updated.Kind != _record.Kind
                || updated.DocumentRevision != _loadedDocRevision
                || !string.Equals(updated.SourceArtifactPath, _loadedImagePath, StringComparison.Ordinal)
                || !string.Equals(updated.TextContent, _record.TextContent, StringComparison.Ordinal)
                || !string.Equals(updated.SwatchColorHex, _record.SwatchColorHex, StringComparison.Ordinal)
                || ((updated.Kind == PinKind.TextCard || updated.Kind == PinKind.ColorSwatch)
                    && (updated.Bounds.Width != _record.Bounds.Width || updated.Bounds.Height != _record.Bounds.Height));

            _record = updated.Clone();

            if (replacementBitmap != null)
            {
                ReplaceDisplayBitmap(ImageFileCodec.CloneClean32bppArgb(replacementBitmap));
                _loadedDocRevision = _record.DocumentRevision;
                _loadedImagePath = _record.SourceArtifactPath;
                _lazyLeasePath = null;
            }
            else if (needReloadImage)
            {
                ReloadBitmapFromRecord();
                _loadedDocRevision = _record.DocumentRevision;
                _loadedImagePath = _record.SourceArtifactPath;
                _lazyLeasePath = null;
            }

            ApplyBoundsFromRecord();
            ApplyOpacityFromRecord();
            ApplyClickThroughStyle();

            if (_record.Visible)
            {
                if (!Visible)
                {
                    Show();
                }
            }
            else
            {
                if (Visible)
                {
                    Hide();
                }
            }

            Invalidate();
        }

        public void CloseFromManager()
        {
            _closingFromManager = true;
            if (!IsDisposed)
            {
                Close();
            }
        }

        public bool StartOleDragDrop()
        {
            string pngPath = EnsureLazyLeasedPngPath();
            if (string.IsNullOrEmpty(pngPath) || !File.Exists(pngPath))
            {
                return false;
            }

            try
            {
                DataObject data = new DataObject(DataFormats.FileDrop, new string[] { pngPath });
                DoDragDrop(data, DragDropEffects.Copy);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hovering = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hovering = false;
            if (!_draggingMove && _resizeHit == 0)
            {
                Cursor = Cursors.Default;
            }
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button == MouseButtons.Right)
            {
                SyncContextMenuState();
                _menu.Font = Theme.UiAt(Native.MonitorScale(PointToScreen(e.Location)));
                _menu.Show(this, e.Location);
                return;
            }

            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            if (_ocrOverlayActive && _ocrWords.Count > 0 && _displayBitmap != null)
            {
                int hitWord = HitTestOcrWord(e.Location);
                if (hitWord >= 0)
                {
                    if ((ModifierKeys & Keys.Shift) == 0 && (ModifierKeys & Keys.Control) == 0)
                    {
                        if (_selectedOcrWordIndices.Count == 1 && _selectedOcrWordIndices.Contains(hitWord))
                            _selectedOcrWordIndices.Clear();
                        else
                        {
                            _selectedOcrWordIndices.Clear();
                            _selectedOcrWordIndices.Add(hitWord);
                        }
                    }
                    else
                    {
                        if (!_selectedOcrWordIndices.Add(hitWord))
                            _selectedOcrWordIndices.Remove(hitWord);
                    }
                    Invalidate();
                    return;
                }
            }

            _mouseDownScreen = Control.MousePosition;
            _dragStartBounds = Bounds;

            if ((ModifierKeys & Keys.Control) != 0)
            {
                _draggingOlePending = true;
                return;
            }

            int hit = HitTestResizeEdge(e.Location);
            if (hit != 0)
            {
                _resizeHit = hit;
                Capture = true;
                return;
            }

            _draggingMove = true;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Point curScreen = Control.MousePosition;

            if (_draggingOlePending)
            {
                int dx = Math.Abs(curScreen.X - _mouseDownScreen.X);
                int dy = Math.Abs(curScreen.Y - _mouseDownScreen.Y);
                if (dx >= SystemInformation.DragSize.Width / 2 || dy >= SystemInformation.DragSize.Height / 2)
                {
                    _draggingOlePending = false;
                    StartOleDragDrop();
                }
                return;
            }

            if (_resizeHit != 0)
            {
                int dx = curScreen.X - _mouseDownScreen.X;
                int dy = curScreen.Y - _mouseDownScreen.Y;
                Rectangle next = ComputeResizedBounds(_dragStartBounds, _resizeHit, dx, dy, _record.AspectLocked && (ModifierKeys & Keys.Shift) == 0);
                Bounds = next;
                return;
            }

            if (_draggingMove)
            {
                int dx = curScreen.X - _mouseDownScreen.X;
                int dy = curScreen.Y - _mouseDownScreen.Y;
                Location = new Point(_dragStartBounds.X + dx, _dragStartBounds.Y + dy);
                return;
            }

            if (_ocrOverlayActive && _ocrWords.Count > 0 && HitTestOcrWord(e.Location) >= 0)
            {
                if (Cursor != Cursors.IBeam) Cursor = Cursors.IBeam;
                return;
            }

            int hoverHit = HitTestResizeEdge(e.Location);
            Cursor c = CursorForHit(hoverHit);
            if (Cursor != c)
            {
                Cursor = c;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _draggingOlePending = false;

            if (_resizeHit != 0)
            {
                _resizeHit = 0;
                Capture = false;
                CommitCurrentBoundsToStore();
                return;
            }

            if (_draggingMove)
            {
                _draggingMove = false;
                Capture = false;
                CommitCurrentBoundsToStore();
                return;
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.Delta == 0) return;

            int steps = e.Delta / 120;
            if (steps == 0) steps = e.Delta > 0 ? 1 : -1;

            if ((ModifierKeys & Keys.Alt) != 0)
            {
                double nextOpacity = _record.Opacity + steps * 0.08;
                SetPinOpacity(nextOpacity);
            }
            else
            {
                double factor = steps > 0 ? Math.Pow(1.12, steps) : Math.Pow(1.0 / 1.12, -steps);
                SetPinZoom(_record.Zoom * factor);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            EccentricPalette p = EccentricUiTheme.Current;
            g.Clear(p.Background);

            if (_displayBitmap != null)
            {
                bool exact = _displayBitmap.Width == ClientSize.Width && _displayBitmap.Height == ClientSize.Height;
                g.InterpolationMode = exact ? InterpolationMode.NearestNeighbor : InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = exact ? PixelOffsetMode.Default : PixelOffsetMode.HighQuality;
                g.DrawImage(_displayBitmap, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
            }

            if (_ocrOverlayActive && _ocrWords.Count > 0 && _displayBitmap != null && _displayBitmap.Width > 0 && _displayBitmap.Height > 0)
            {
                using (Pen outline = new Pen(Color.FromArgb(160, p.FocusRing.R, p.FocusRing.G, p.FocusRing.B), 1f))
                using (SolidBrush selFill = new SolidBrush(Color.FromArgb(115, p.Grape.R, p.Grape.G, p.Grape.B)))
                using (Pen selPen = new Pen(p.Blush, 1.5f))
                {
                    for (int i = 0; i < _ocrWords.Count; i++)
                    {
                        Rectangle mapped = MapImageRectToClient(_ocrWords[i].Bounds);
                        if (mapped.Width <= 0 || mapped.Height <= 0) continue;
                        if (_selectedOcrWordIndices.Contains(i))
                        {
                            g.FillRectangle(selFill, mapped);
                            g.DrawRectangle(selPen, mapped);
                        }
                        else
                        {
                            g.DrawRectangle(outline, mapped);
                        }
                    }
                }
            }

            Color border = _record.OwnerKind == PinOwnerKind.AgentSession && !_record.AdoptedByUser
                ? p.Grape
                : (_hovering ? p.Blush : p.Slate);

            using (Pen pen = new Pen(border, 1f))
            {
                g.DrawRectangle(pen, 0, 0, Math.Max(0, ClientSize.Width - 1), Math.Max(0, ClientSize.Height - 1));
            }

            if (_record.OwnerKind == PinOwnerKind.AgentSession && !_record.AdoptedByUser)
            {
                float scale = DpiLayout.ScaleForForm(this);
                Rectangle tagRect = new Rectangle(DpiLayout.S(4, scale), DpiLayout.S(4, scale), DpiLayout.S(52, scale), DpiLayout.S(18, scale));
                if (ClientSize.Width > tagRect.Right + 4 && ClientSize.Height > tagRect.Bottom + 4)
                {
                    Theme.FillRounded(g, tagRect, DpiLayout.S(4, scale), Color.FromArgb(225, p.Grape.R, p.Grape.G, p.Grape.B));
                    TextRenderer.DrawText(
                        g,
                        "AGENT",
                        DpiLayout.UiFont(scale, 10.5f, true),
                        tagRect,
                        p.AccentText,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EccentricUiTheme.ThemeChanged -= _onThemeChanged;
            if (!_closingFromManager)
            {
                string code, err;
                _store.ClosePin(_record.PinId, PinOwnerKind.User, null, out code, out err);
            }
            _manager.NotifyFormClosed(_record.PinId);
            ReplaceDisplayBitmap(null);
            _menu.Dispose();
            base.OnFormClosed(e);
        }

        private ContextMenuStrip BuildContextMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Renderer = EccentricUiTheme.CreateMenuRenderer(EccentricUiTheme.Current);
            menu.ShowImageMargin = false;
            menu.ShowCheckMargin = true;

            ToolStripMenuItem miCopyImg = new ToolStripMenuItem("Copy Image");
            miCopyImg.Click += delegate { CopyPinImage(); };

            ToolStripMenuItem miCopyFile = new ToolStripMenuItem("Copy File");
            miCopyFile.Click += delegate { CopyPinFile(); };

            ToolStripMenuItem miSaveAs = new ToolStripMenuItem("Save As...");
            miSaveAs.Click += delegate { SavePinAs(); };

            ToolStripMenuItem miDragFile = new ToolStripMenuItem("Drag Out as PNG (Ctrl+Drag)");
            miDragFile.Click += delegate { StartOleDragDrop(); };

            _miReAnnotate = new ToolStripMenuItem("Re-Annotate...");
            _miReAnnotate.Click += delegate { RequestReAnnotate(); };

            _miOcr = new ToolStripMenuItem("OCR Text Review...");
            _miOcr.Click += delegate { RequestOcr(); };

            _miOcrOverlay = new ToolStripMenuItem("Selectable Text Overlay (OCR-10)");
            _miOcrOverlay.Click += delegate { ToggleOcrTextOverlay(); };

            _miCopyOverlayText = new ToolStripMenuItem("Copy Selected Overlay Text");
            _miCopyOverlayText.Click += delegate { CopySelectedOcrOverlayText(); };

            _miAdopt = new ToolStripMenuItem("Adopt Pin (Keep Permanently)");
            _miAdopt.Click += delegate { AdoptCurrentPin(); };

            ToolStripMenuItem miZoom = new ToolStripMenuItem("Zoom");
            ToolStripMenuItem miZoom100 = new ToolStripMenuItem("100% (Actual Size)");
            miZoom100.Click += delegate { SetPinZoom(1.0); };
            ToolStripMenuItem miZoomFit = new ToolStripMenuItem("Fit to Monitor");
            miZoomFit.Click += delegate { FitToMonitor(); };
            ToolStripMenuItem miZoomIn = new ToolStripMenuItem("Zoom In (+25%)");
            miZoomIn.Click += delegate { SetPinZoom(_record.Zoom * 1.25); };
            ToolStripMenuItem miZoomOut = new ToolStripMenuItem("Zoom Out (-20%)");
            miZoomOut.Click += delegate { SetPinZoom(_record.Zoom * 0.8); };
            miZoom.DropDownItems.AddRange(new ToolStripItem[] { miZoom100, miZoomFit, miZoomIn, miZoomOut });

            ToolStripMenuItem miOpacity = new ToolStripMenuItem("Opacity");
            int[] opacityPercents = new int[] { 100, 85, 70, 50, 30, 15 };
            for (int i = 0; i < opacityPercents.Length; i++)
            {
                int pct = opacityPercents[i];
                string label = pct == 100 ? "100% (Reset)" : pct.ToString(CultureInfo.InvariantCulture) + "%";
                ToolStripMenuItem miOp = new ToolStripMenuItem(label);
                miOp.Click += delegate { SetPinOpacity(pct / 100.0); };
                miOpacity.DropDownItems.Add(miOp);
            }

            _miAspectLock = new ToolStripMenuItem("Lock Aspect Ratio");
            _miAspectLock.Click += delegate { ToggleAspectLock(); };

            _miClickThrough = new ToolStripMenuItem("Click-Through");
            _miClickThrough.Click += delegate { ToggleClickThrough(); };

            ToolStripMenuItem miClose = new ToolStripMenuItem("Close Pin");
            miClose.Click += delegate { CloseByUser(); };

            menu.Items.AddRange(new ToolStripItem[]
            {
                miCopyImg,
                miCopyFile,
                miSaveAs,
                miDragFile,
                new ToolStripSeparator(),
                _miReAnnotate,
                _miOcr,
                _miOcrOverlay,
                _miCopyOverlayText,
                _miAdopt,
                new ToolStripSeparator(),
                miZoom,
                miOpacity,
                _miAspectLock,
                _miClickThrough,
                new ToolStripSeparator(),
                miClose
            });

            return menu;
        }

        private void SyncContextMenuState()
        {
            bool isAgent = _record.OwnerKind == PinOwnerKind.AgentSession && !_record.AdoptedByUser;
            _miAdopt.Visible = isAgent;
            _miAdopt.Enabled = isAgent;

            _miAspectLock.Checked = _record.AspectLocked;
            _miClickThrough.Checked = _record.ClickThrough;
            _miClickThrough.Enabled = _record.ClickThrough || _store.RecoveryRouteAvailable;
            _miReAnnotate.Enabled = _displayBitmap != null;
            _miOcr.Enabled = _displayBitmap != null;
            _miOcrOverlay.Checked = _ocrOverlayActive;
            _miOcrOverlay.Enabled = _displayBitmap != null;
            _miCopyOverlayText.Visible = _ocrOverlayActive && _ocrWords.Count > 0;
            _miCopyOverlayText.Enabled = _selectedOcrWordIndices.Count > 0;
        }

        private void CopyPinImage()
        {
            using (Bitmap bmp = RenderCurrentPinBitmap())
            {
                if (bmp == null) return;
                ClipboardService.WriteImage(bmp);
            }
        }

        private void CopyPinFile()
        {
            string pngPath = EnsureLazyLeasedPngPath();
            if (string.IsNullOrEmpty(pngPath)) return;
            ClipboardService.WriteFileDrop(pngPath);
        }

        private void SavePinAs()
        {
            using (Bitmap bmp = RenderCurrentPinBitmap())
            {
                if (bmp == null) return;

                bool prevTop = TopMost;
                TopMost = false;
                try
                {
                    using (SaveFileDialog dlg = new SaveFileDialog())
                    {
                        dlg.Filter = "PNG image (*.png)|*.png|JPEG image (*.jpg;*.jpeg)|*.jpg;*.jpeg|Bitmap (*.bmp)|*.bmp|GIF image (*.gif)|*.gif|TIFF image (*.tif;*.tiff)|*.tif;*.tiff";
                        dlg.DefaultExt = "png";
                        dlg.AddExtension = true;
                        dlg.OverwritePrompt = true;
                        dlg.FileName = "pin_" + (_record.PinId ?? "image");
                        string folder = EccentricSettings.Current.SaveFolder;
                        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
                        {
                            dlg.InitialDirectory = folder;
                        }
                        if (dlg.ShowDialog(this) == DialogResult.OK)
                        {
                            ArtifactReceipt receipt;
                            string code, err;
                            if (!ImageFileCodec.TrySaveBitmapAtomic(
                                bmp,
                                dlg.FileName,
                                null,
                                EccentricSettings.Current.JpegQuality,
                                true,
                                true,
                                "user_export",
                                null,
                                false,
                                _record.DocumentRevision,
                                null,
                                out receipt,
                                out code,
                                out err))
                            {
                                MessageBox.Show(this, "Unable to save pin:\n" + err, EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                            }
                        }
                    }
                }
                finally
                {
                    TopMost = prevTop;
                }
            }
        }

        private void RequestReAnnotate()
        {
            if (_manager.ReAnnotateHandler == null)
            {
                MessageBox.Show(this, "Re-Annotate is available when running from the Eccentric tray host.", EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            using (Bitmap bmp = RenderCurrentPinBitmap())
            {
                if (bmp != null)
                {
                    _manager.ReAnnotateHandler(_record.Clone(), bmp);
                }
            }
        }

        private void RequestOcr()
        {
            if (_manager.OcrHandler != null)
            {
                using (Bitmap bmp = RenderCurrentPinBitmap())
                {
                    if (bmp != null)
                    {
                        _manager.OcrHandler(_record.Clone(), bmp);
                    }
                }
                return;
            }

            string pngPath = EnsureLazyLeasedPngPath();
            if (string.IsNullOrEmpty(pngPath) || !File.Exists(pngPath))
            {
                MessageBox.Show(this, "Unable to prepare local PNG for offline OCR review.", EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string packsDir = Path.Combine(EccentricSettings.Current.ProfileRoot, "packs");
            OcrReviewForm review = new OcrReviewForm(pngPath, Path.Combine(packsDir, "ocr-tesseract"), Path.Combine(packsDir, "barcode-zbar"), null);
            review.Show();
        }

        private void ToggleOcrTextOverlay()
        {
            if (_ocrOverlayActive)
            {
                _ocrOverlayActive = false;
                _selectedOcrWordIndices.Clear();
                Invalidate();
                return;
            }

            string pngPath = EnsureLazyLeasedPngPath();
            if (string.IsNullOrEmpty(pngPath) || !File.Exists(pngPath))
            {
                MessageBox.Show(this, "Unable to prepare local PNG for selectable OCR text overlay.", EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string ocrPack = Path.Combine(Path.Combine(EccentricSettings.Current.ProfileRoot, "packs"), "ocr-tesseract");
            OcrTextResult res;
            string code, err;
            if (!OcrEngine.TryExtractText(pngPath, ocrPack, "eng", 15000, out res, out code, out err))
            {
                MessageBox.Show(this, "Selectable OCR overlay unavailable (" + code + "): " + err, EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _ocrWords = res != null && res.Words != null ? new List<OcrWordBox>(res.Words) : new List<OcrWordBox>();
            _selectedOcrWordIndices.Clear();
            _ocrOverlayActive = true;
            Invalidate();
        }

        private void CopySelectedOcrOverlayText()
        {
            if (_ocrWords.Count == 0 || _selectedOcrWordIndices.Count == 0) return;
            List<int> indices = new List<int>(_selectedOcrWordIndices);
            indices.Sort();
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            int prevLine = -1;
            for (int i = 0; i < indices.Count; i++)
            {
                OcrWordBox w = _ocrWords[indices[i]];
                if (sb.Length > 0) sb.Append(prevLine >= 0 && w.LineNum != prevLine ? Environment.NewLine : " ");
                sb.Append(w.Text);
                prevLine = w.LineNum;
            }
            if (sb.Length > 0) ClipboardService.WriteText(sb.ToString());
        }

        private Rectangle MapImageRectToClient(IntRect imgRect)
        {
            if (_displayBitmap == null || _displayBitmap.Width <= 0 || _displayBitmap.Height <= 0)
                return Rectangle.Empty;
            double sx = (double)ClientSize.Width / _displayBitmap.Width;
            double sy = (double)ClientSize.Height / _displayBitmap.Height;
            int x = (int)Math.Floor(imgRect.X * sx);
            int y = (int)Math.Floor(imgRect.Y * sy);
            int w = Math.Max(2, (int)Math.Ceiling(imgRect.Width * sx));
            int h = Math.Max(2, (int)Math.Ceiling(imgRect.Height * sy));
            return new Rectangle(x, y, w, h);
        }

        private int HitTestOcrWord(Point clientPt)
        {
            for (int i = 0; i < _ocrWords.Count; i++)
            {
                if (MapImageRectToClient(_ocrWords[i].Bounds).Contains(clientPt))
                    return i;
            }
            return -1;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.C) && _ocrOverlayActive && _selectedOcrWordIndices.Count > 0)
            {
                CopySelectedOcrOverlayText();
                return true;
            }
            if (keyData == Keys.Escape && _ocrOverlayActive)
            {
                _selectedOcrWordIndices.Clear();
                Invalidate();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void AdoptCurrentPin()
        {
            PinRecord adopted;
            string code, err;
            if (_store.UserAdoptPin(_record.PinId, out adopted, out code, out err))
            {
                ApplyRecord(adopted, null);
            }
        }

        private void ToggleAspectLock()
        {
            _record.AspectLocked = !_record.AspectLocked;
        }

        private void ToggleClickThrough()
        {
            bool target = !_record.ClickThrough;
            if (target && !_store.RecoveryRouteAvailable)
            {
                MessageBox.Show(this, "Click-through cannot be enabled without an active recovery route (tray icon).", EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            PinRecord updated;
            string code, err;
            if (_store.TryUpdatePin(_record.PinId, PinOwnerKind.User, null, null, null, null, null, target, null, null, out updated, out code, out err))
            {
                ApplyRecord(updated, null);
            }
        }

        public void SetPinOpacity(double newOpacity)
        {
            double clamped = Math.Max(PinStateStore.MinOpacity, Math.Min(PinStateStore.MaxOpacity, newOpacity));
            PinRecord updated;
            string code, err;
            if (_store.TryUpdatePin(_record.PinId, PinOwnerKind.User, null, null, clamped, null, null, null, null, null, out updated, out code, out err))
            {
                ApplyRecord(updated, null);
            }
        }

        public void SetPinZoom(double newZoom)
        {
            double clamped = Math.Max(PinStateStore.MinZoom, Math.Min(PinStateStore.MaxZoom, newZoom));
            PinRecord updated;
            string code, err;
            if (_store.TryUpdatePin(_record.PinId, PinOwnerKind.User, null, null, null, clamped, null, null, null, null, out updated, out code, out err))
            {
                ApplyRecord(updated, null);
            }
        }

        public void FitToMonitor()
        {
            Screen scr = Screen.FromRectangle(Bounds);
            Rectangle wa = scr.WorkingArea;
            int refW = _record.OriginalWidthPx > 0 ? _record.OriginalWidthPx : Math.Max(1, _record.Bounds.Width);
            int refH = _record.OriginalHeightPx > 0 ? _record.OriginalHeightPx : Math.Max(1, _record.Bounds.Height);
            double fitScale = Math.Min((wa.Width * 0.85) / refW, (wa.Height * 0.85) / refH);
            double clampedZoom = Math.Max(PinStateStore.MinZoom, Math.Min(PinStateStore.MaxZoom, fitScale));

            int newW = Math.Max(MinPinWidth, (int)Math.Round(refW * clampedZoom));
            int newH = Math.Max(MinPinHeight, (int)Math.Round(refH * clampedZoom));
            int newX = Math.Max(wa.Left, Math.Min(wa.Right - newW, _record.Bounds.X));
            int newY = Math.Max(wa.Top, Math.Min(wa.Bottom - newH, _record.Bounds.Y));

            PinRecord updated;
            string code, err;
            if (_store.TryUpdatePin(
                _record.PinId,
                PinOwnerKind.User,
                null,
                new IntRect(newX, newY, newW, newH),
                null,
                clampedZoom,
                null,
                null,
                null,
                null,
                out updated,
                out code,
                out err))
            {
                ApplyRecord(updated, null);
            }
        }

        public void CloseByUser()
        {
            string code, err;
            _store.ClosePin(_record.PinId, PinOwnerKind.User, null, out code, out err);
            _closingFromManager = true;
            Close();
        }

        private void CommitCurrentBoundsToStore()
        {
            Rectangle b = Bounds;
            double? updatedZoom = null;
            if (_record.OriginalWidthPx > 0)
            {
                updatedZoom = Math.Max(PinStateStore.MinZoom, Math.Min(PinStateStore.MaxZoom, (double)b.Width / _record.OriginalWidthPx));
            }
            PinRecord updated;
            string code, err;
            if (_store.TryUpdatePin(
                _record.PinId,
                PinOwnerKind.User,
                null,
                IntRect.FromDrawingRectangle(b),
                null,
                updatedZoom,
                null,
                null,
                null,
                null,
                out updated,
                out code,
                out err))
            {
                ApplyRecord(updated, null);
            }
        }

        private string EnsureLazyLeasedPngPath()
        {
            if (!string.IsNullOrEmpty(_lazyLeasePath) && File.Exists(_lazyLeasePath))
            {
                return _lazyLeasePath;
            }
            if (!string.IsNullOrEmpty(_record.SourceArtifactPath) && File.Exists(_record.SourceArtifactPath))
            {
                string ext = Path.GetExtension(_record.SourceArtifactPath);
                if (string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase))
                {
                    return _record.SourceArtifactPath;
                }
            }

            using (Bitmap bmp = RenderCurrentPinBitmap())
            {
                if (bmp == null) return null;
                string cacheRoot = EccentricCaptureHandoff.GetLazyCacheRoot(null);
                byte[] pngBytes = EccentricCaptureHandoff.EncodeCleanPngBytes(bmp);
                ArtifactLeaseStore leaseStore = new ArtifactLeaseStore(cacheRoot);
                int swept;
                leaseStore.SweepExpired(out swept);
                LeaseEntry entry;
                string code, err;
                if (leaseStore.CreateLeasedArtifact(
                    pngBytes,
                    ".png",
                    "image",
                    "image/png",
                    bmp.Width,
                    bmp.Height,
                    EditionProfile.Eccentric.Id,
                    ResourceBudgets.DefaultLeaseMinutes,
                    false,
                    out entry,
                    out code,
                    out err))
                {
                    _lazyLeasePath = entry.Path;
                    return _lazyLeasePath;
                }
            }

            return null;
        }

        private Bitmap RenderCurrentPinBitmap()
        {
            if (_displayBitmap != null)
            {
                return ImageFileCodec.CloneClean32bppArgb(_displayBitmap);
            }
            if (_record.Kind == PinKind.TextCard || _record.Kind == PinKind.ColorSwatch)
            {
                return _store.RenderCardBitmap(_record);
            }
            return null;
        }

        private void ReloadBitmapFromRecord()
        {
            if (_record.Kind == PinKind.TextCard || _record.Kind == PinKind.ColorSwatch)
            {
                ReplaceDisplayBitmap(_store.RenderCardBitmap(_record));
                return;
            }

            if (!string.IsNullOrEmpty(_record.SourceArtifactPath) && File.Exists(_record.SourceArtifactPath))
            {
                Bitmap loaded;
                ImageHeaderInfo hdr;
                string code, err;
                if (ImageFileCodec.TryLoadBitmapBounded(_record.SourceArtifactPath, out loaded, out hdr, out code, out err))
                {
                    ReplaceDisplayBitmap(loaded);
                    return;
                }
            }

            if (_displayBitmap == null)
            {
                Bitmap placeholder = new Bitmap(Math.Max(64, _record.Bounds.Width), Math.Max(48, _record.Bounds.Height), PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(placeholder))
                {
                    g.Clear(Theme.Surface);
                }
                ReplaceDisplayBitmap(placeholder);
            }
        }

        private void ReplaceDisplayBitmap(Bitmap next)
        {
            if (_displayBitmap != null)
            {
                _displayBitmap.Dispose();
            }
            _displayBitmap = next;
        }

        private void ApplyBoundsFromRecord()
        {
            if (!_record.Bounds.IsEmpty)
            {
                Rectangle target = _record.Bounds.ToDrawingRectangle();
                if (Bounds != target)
                {
                    Bounds = target;
                }
            }
        }

        private void ApplyOpacityFromRecord()
        {
            double op = Math.Max(PinStateStore.MinOpacity, Math.Min(PinStateStore.MaxOpacity, _record.Opacity));
            if (Math.Abs(Opacity - op) > 0.005)
            {
                Opacity = op;
            }
        }

        private void ApplyClickThroughStyle()
        {
            bool shouldBeClickThrough = _record.ClickThrough && _store.RecoveryRouteAvailable;
            if (shouldBeClickThrough == _clickThroughApplied)
            {
                return;
            }
            _clickThroughApplied = shouldBeClickThrough;

            if (IsHandleCreated)
            {
                try
                {
                    int ex = Native.GetWindowLong(Handle, Native.GWL_EXSTYLE);
                    if (shouldBeClickThrough)
                    {
                        ex |= Native.WS_EX_TRANSPARENT;
                    }
                    else
                    {
                        ex &= ~Native.WS_EX_TRANSPARENT;
                    }
                    Native.SetWindowLong(Handle, Native.GWL_EXSTYLE, ex);
                }
                catch (Exception)
                {
                }
            }
        }

        private int HitTestResizeEdge(Point p)
        {
            bool left = p.X <= ResizeEdgePx;
            bool right = p.X >= ClientSize.Width - ResizeEdgePx;
            bool top = p.Y <= ResizeEdgePx;
            bool bottom = p.Y >= ClientSize.Height - ResizeEdgePx;

            if (top && left) return 1;
            if (top && right) return 3;
            if (bottom && right) return 5;
            if (bottom && left) return 7;
            if (top) return 2;
            if (right) return 4;
            if (bottom) return 6;
            if (left) return 8;
            return 0;
        }

        private static Cursor CursorForHit(int hit)
        {
            switch (hit)
            {
                case 1:
                case 5:
                    return Cursors.SizeNWSE;
                case 3:
                case 7:
                    return Cursors.SizeNESW;
                case 2:
                case 6:
                    return Cursors.SizeNS;
                case 4:
                case 8:
                    return Cursors.SizeWE;
                default:
                    return Cursors.Default;
            }
        }

        private Rectangle ComputeResizedBounds(Rectangle orig, int hit, int dx, int dy, bool lockAspect)
        {
            int l = orig.Left;
            int t = orig.Top;
            int r = orig.Right;
            int b = orig.Bottom;

            if (hit == 1 || hit == 7 || hit == 8) l += dx;
            if (hit == 3 || hit == 4 || hit == 5) r += dx;
            if (hit == 1 || hit == 2 || hit == 3) t += dy;
            if (hit == 5 || hit == 6 || hit == 7) b += dy;

            int w = Math.Max(MinPinWidth, r - l);
            int h = Math.Max(MinPinHeight, b - t);

            if (lockAspect && orig.Width > 0 && orig.Height > 0)
            {
                double aspect = (double)orig.Width / (double)orig.Height;
                if (hit == 2 || hit == 6)
                {
                    w = Math.Max(MinPinWidth, (int)Math.Round(h * aspect));
                }
                else if (hit == 4 || hit == 8)
                {
                    h = Math.Max(MinPinHeight, (int)Math.Round(w / aspect));
                }
                else
                {
                    int dw = Math.Abs(w - orig.Width);
                    int dh = Math.Abs(h - orig.Height);
                    if (dw >= dh)
                    {
                        h = Math.Max(MinPinHeight, (int)Math.Round(w / aspect));
                    }
                    else
                    {
                        w = Math.Max(MinPinWidth, (int)Math.Round(h * aspect));
                    }
                }
            }

            int finalX = (hit == 1 || hit == 7 || hit == 8) ? (orig.Right - w) : orig.Left;
            int finalY = (hit == 1 || hit == 2 || hit == 3) ? (orig.Bottom - h) : orig.Top;
            return new Rectangle(finalX, finalY, w, h);
        }
    }

    public sealed class PinManager
    {
        private readonly PinStateStore _store;
        private readonly Control _uiMarshaler;
        private readonly Dictionary<string, PinForm> _forms = new Dictionary<string, PinForm>(StringComparer.Ordinal);
        private bool _allHiddenByToggle;

        public Action<PinRecord, Bitmap> ReAnnotateHandler;
        public Action<PinRecord, Bitmap> OcrHandler;

        public PinManager(PinStateStore store)
            : this(store, null)
        {
        }

        public PinManager(PinStateStore store, Control uiMarshaler)
        {
            if (store == null) throw new ArgumentNullException("store");
            _store = store;
            _uiMarshaler = uiMarshaler;
        }

        public PinStateStore Store
        {
            get { return _store; }
        }

        public int OpenFormCount
        {
            get { return _forms.Count; }
        }

        public void SyncFromStore()
        {
            if (_uiMarshaler != null && _uiMarshaler.InvokeRequired)
            {
                _uiMarshaler.Invoke(new MethodInvoker(SyncFromStore));
                return;
            }

            List<PinRecord> active = _store.ListPins(PinOwnerKind.User, null);
            HashSet<string> activeIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < active.Count; i++)
            {
                PinRecord rec = active[i];
                activeIds.Add(rec.PinId);

                PinForm existing;
                if (_forms.TryGetValue(rec.PinId, out existing))
                {
                    existing.ApplyRecord(rec, null);
                }
                else
                {
                    PinForm created = new PinForm(_store, this, rec, null);
                    _forms[rec.PinId] = created;
                    if (rec.Visible)
                    {
                        created.Show();
                    }
                }
            }

            List<string> staleIds = new List<string>();
            foreach (KeyValuePair<string, PinForm> kv in _forms)
            {
                if (!activeIds.Contains(kv.Key))
                {
                    staleIds.Add(kv.Key);
                }
            }

            for (int i = 0; i < staleIds.Count; i++)
            {
                PinForm form;
                if (_forms.TryGetValue(staleIds[i], out form))
                {
                    _forms.Remove(staleIds[i]);
                    form.CloseFromManager();
                }
            }
        }

        public bool CreateAndShowPin(
            PinKind kind,
            PinOwnerKind owner,
            string sessionId,
            string docId,
            int docRevision,
            PinFollowMode followMode,
            string imagePath,
            string textContent,
            string swatchHex,
            IntRect bounds,
            Bitmap initialBitmap,
            out PinRecord pin,
            out string code,
            out string error)
        {
            int origW = initialBitmap != null ? initialBitmap.Width : bounds.Width;
            int origH = initialBitmap != null ? initialBitmap.Height : bounds.Height;

            if (!_store.CreatePin(
                kind,
                owner,
                sessionId,
                docId,
                docRevision,
                followMode,
                imagePath,
                textContent,
                swatchHex,
                bounds,
                origW,
                origH,
                out pin,
                out code,
                out error))
            {
                return false;
            }

            ShowPinFormForRecord(pin, initialBitmap);
            return true;
        }

        public bool CreateUserImagePin(
            Bitmap bmp,
            IntRect? bounds,
            string docId,
            int docRevision,
            string sourceArtifactPath,
            out PinRecord pin,
            out string error)
        {
            pin = null;
            if (bmp == null)
            {
                error = "Bitmap cannot be null.";
                return false;
            }

            string effectivePath = sourceArtifactPath;
            if (string.IsNullOrEmpty(effectivePath))
            {
                string cacheRoot = EccentricCaptureHandoff.GetLazyCacheRoot(null);
                byte[] pngBytes = EccentricCaptureHandoff.EncodeCleanPngBytes(bmp);
                ArtifactLeaseStore leaseStore = new ArtifactLeaseStore(cacheRoot);
                int swept;
                leaseStore.SweepExpired(out swept);
                LeaseEntry entry;
                string leaseCode;
                if (leaseStore.CreateLeasedArtifact(
                    pngBytes,
                    ".png",
                    "image",
                    "image/png",
                    bmp.Width,
                    bmp.Height,
                    EditionProfile.Eccentric.Id,
                    ResourceBudgets.DefaultLeaseMinutes,
                    false,
                    out entry,
                    out leaseCode,
                    out error))
                {
                    effectivePath = entry.Path;
                }
            }

            IntRect effectiveBounds = bounds.HasValue && !bounds.Value.IsEmpty
                ? bounds.Value
                : ComputeDefaultPlacement(bmp.Width, bmp.Height);

            string code;
            return CreateAndShowPin(
                PinKind.Image,
                PinOwnerKind.User,
                null,
                docId,
                docRevision,
                PinFollowMode.StaticSnapshot,
                effectivePath,
                null,
                null,
                effectiveBounds,
                bmp,
                out pin,
                out code,
                out error);
        }

        public bool UpdatePinVisual(string pinId, Bitmap newBitmap, int newDocRevision, out string error)
        {
            error = null;
            PinRecord updated;
            string code;
            if (!_store.TryUpdatePin(pinId, PinOwnerKind.User, null, null, null, null, null, null, newDocRevision, null, out updated, out code, out error))
            {
                return false;
            }

            ShowPinFormForRecord(updated, newBitmap);
            return true;
        }

        public void ClosePinWindow(string pinId)
        {
            if (string.IsNullOrEmpty(pinId)) return;
            if (_uiMarshaler != null && _uiMarshaler.InvokeRequired)
            {
                _uiMarshaler.Invoke(new MethodInvoker(delegate { ClosePinWindow(pinId); }));
                return;
            }

            PinForm form;
            if (_forms.TryGetValue(pinId, out form))
            {
                _forms.Remove(pinId);
                form.CloseFromManager();
            }
        }

        public int HideAll()
        {
            int count = _store.SetAllVisible(false, PinOwnerKind.User, null);
            _allHiddenByToggle = true;
            SyncFromStore();
            return count;
        }

        public int RestoreAll()
        {
            int count = _store.SetAllVisible(true, PinOwnerKind.User, null);
            _allHiddenByToggle = false;
            SyncFromStore();
            return count;
        }

        public bool ToggleHideRestoreAll()
        {
            if (_allHiddenByToggle)
            {
                RestoreAll();
                return false;
            }
            HideAll();
            return true;
        }

        public int RecoverOffscreen()
        {
            IntRect[] monitors = EccentricCaptureHandoff.GetCurrentMonitorBounds();
            int count = _store.RecoverOffscreenPins(monitors);
            SyncFromStore();
            return count;
        }

        public void DisableAllClickThrough()
        {
            List<PinRecord> all = _store.ListPins(PinOwnerKind.User, null);
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].ClickThrough)
                {
                    PinRecord ignored;
                    string code, err;
                    _store.TryUpdatePin(all[i].PinId, PinOwnerKind.User, null, null, null, null, null, false, null, null, out ignored, out code, out err);
                }
            }
            SyncFromStore();
        }

        public bool PinClipboardImageOneTime(out PinRecord pin, out string error)
        {
            pin = null;
            error = null;

            Bitmap clipBmp = ReadClipboardImageOnceSta(out error);
            if (clipBmp == null)
            {
                if (string.IsNullOrEmpty(error))
                {
                    error = "Clipboard does not contain an image.";
                }
                return false;
            }

            try
            {
                long pixels;
                long bytes;
                if (!GeometryMath.TryComputePixelBytes(
                    clipBmp.Width,
                    clipBmp.Height,
                    4,
                    ResourceBudgets.MaxDecodedPixels,
                    ResourceBudgets.MaxDecodedBytes,
                    out pixels,
                    out bytes,
                    out error))
                {
                    return false;
                }

                return CreateUserImagePin(clipBmp, null, null, 0, null, out pin, out error);
            }
            finally
            {
                clipBmp.Dispose();
            }
        }

        public bool PinTextCard(string text, IntRect? bounds, out PinRecord pin, out string error)
        {
            IntRect effectiveBounds = bounds.HasValue && !bounds.Value.IsEmpty
                ? bounds.Value
                : ComputeDefaultPlacement(340, 180);

            string code;
            return CreateAndShowPin(
                PinKind.TextCard,
                PinOwnerKind.User,
                null,
                null,
                0,
                PinFollowMode.StaticSnapshot,
                null,
                text ?? "",
                null,
                effectiveBounds,
                null,
                out pin,
                out code,
                out error);
        }

        public bool PinColorSwatch(string hexColor, IntRect? bounds, out PinRecord pin, out string error)
        {
            IntRect effectiveBounds = bounds.HasValue && !bounds.Value.IsEmpty
                ? bounds.Value
                : ComputeDefaultPlacement(280, 120);

            string code;
            return CreateAndShowPin(
                PinKind.ColorSwatch,
                PinOwnerKind.User,
                null,
                null,
                0,
                PinFollowMode.StaticSnapshot,
                null,
                null,
                hexColor,
                effectiveBounds,
                null,
                out pin,
                out code,
                out error);
        }

        public void CloseAllForms()
        {
            if (_uiMarshaler != null && _uiMarshaler.InvokeRequired)
            {
                _uiMarshaler.Invoke(new MethodInvoker(CloseAllForms));
                return;
            }

            List<PinForm> copy = new List<PinForm>(_forms.Values);
            _forms.Clear();
            for (int i = 0; i < copy.Count; i++)
            {
                copy[i].CloseFromManager();
            }
        }

        internal void NotifyFormClosed(string pinId)
        {
            if (!string.IsNullOrEmpty(pinId))
            {
                _forms.Remove(pinId);
            }
        }

        private void ShowPinFormForRecord(PinRecord pin, Bitmap initialBitmap)
        {
            if (_uiMarshaler != null && _uiMarshaler.InvokeRequired)
            {
                Bitmap cloned = initialBitmap != null ? ImageFileCodec.CloneClean32bppArgb(initialBitmap) : null;
                _uiMarshaler.Invoke(new MethodInvoker(delegate
                {
                    try
                    {
                        ShowPinFormOnUiThread(pin, cloned);
                    }
                    finally
                    {
                        if (cloned != null) cloned.Dispose();
                    }
                }));
                return;
            }

            ShowPinFormOnUiThread(pin, initialBitmap);
        }

        private void ShowPinFormOnUiThread(PinRecord pin, Bitmap initialBitmap)
        {
            PinForm existing;
            if (_forms.TryGetValue(pin.PinId, out existing))
            {
                existing.ApplyRecord(pin, initialBitmap);
            }
            else
            {
                PinForm form = new PinForm(_store, this, pin, initialBitmap);
                _forms[pin.PinId] = form;
                if (pin.Visible)
                {
                    form.Show();
                }
            }
        }

        private static IntRect ComputeDefaultPlacement(int contentW, int contentH)
        {
            Rectangle wa = Screen.FromPoint(Cursor.Position).WorkingArea;
            int maxW = Math.Max(120, (int)Math.Round(wa.Width * 0.65));
            int maxH = Math.Max(90, (int)Math.Round(wa.Height * 0.65));
            double scale = Math.Min(1.0, Math.Min((double)maxW / Math.Max(1, contentW), (double)maxH / Math.Max(1, contentH)));
            int w = Math.Max(64, (int)Math.Round(contentW * scale));
            int h = Math.Max(48, (int)Math.Round(contentH * scale));
            int x = wa.Left + Math.Max(16, (wa.Width - w) / 2);
            int y = wa.Top + Math.Max(16, (wa.Height - h) / 2);
            return new IntRect(x, y, w, h);
        }

        private static Bitmap ReadClipboardImageOnceSta(out string error)
        {
            error = null;
            if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA)
            {
                return ReadClipboardImageDirect(out error);
            }

            Bitmap result = null;
            string threadErr = null;
            Thread sta = new Thread(delegate()
            {
                result = ReadClipboardImageDirect(out threadErr);
            });
            sta.SetApartmentState(ApartmentState.STA);
            sta.IsBackground = true;
            sta.Start();
            sta.Join();
            error = threadErr;
            return result;
        }

        private static Bitmap ReadClipboardImageDirect(out string error)
        {
            error = null;
            try
            {
                if (!Clipboard.ContainsImage())
                {
                    error = "Clipboard does not contain an image.";
                    return null;
                }
                using (Image img = Clipboard.GetImage())
                {
                    if (img == null || img.Width <= 0 || img.Height <= 0)
                    {
                        error = "Clipboard image is empty or unreadable.";
                        return null;
                    }
                    using (Bitmap bmp = new Bitmap(img))
                    {
                        return ImageFileCodec.CloneClean32bppArgb(bmp);
                    }
                }
            }
            catch (Exception ex)
            {
                error = "Unable to read image from clipboard: " + ex.Message;
                return null;
            }
        }
    }

    internal sealed class PinCardInputDialog : Form
    {
        private readonly RadioButton _rbText;
        private readonly RadioButton _rbSwatch;
        private readonly TextBox _tbInput;
        private readonly Panel _swatchPreview;
        private readonly Label _lblHint;

        public PinCardInputDialog()
        {
            float scale = DpiLayout.ScaleForForm(this);
            AutoScaleMode = AutoScaleMode.None;
            Text = EditionProfile.Eccentric.DisplayName + " — Pin Card";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            StartPosition = FormStartPosition.CenterScreen;
            Font = DpiLayout.UiFont(scale, 12f, false);
            ClientSize = DpiLayout.Sz(400, 234, scale);

            Label lblTitle = new Label();
            lblTitle.Text = "Pin a Text Note or Color Swatch Card";
            lblTitle.Font = DpiLayout.UiFont(scale, 13f, true);
            lblTitle.SetBounds(DpiLayout.S(16, scale), DpiLayout.S(14, scale), DpiLayout.S(368, scale), DpiLayout.S(24, scale));

            _rbText = new RadioButton();
            _rbText.Text = "Text Card";
            _rbText.Checked = true;
            _rbText.SetBounds(DpiLayout.S(16, scale), DpiLayout.S(46, scale), DpiLayout.S(116, scale), DpiLayout.S(22, scale));

            _rbSwatch = new RadioButton();
            _rbSwatch.Text = "Color Swatch (#RRGGBB)";
            _rbSwatch.SetBounds(DpiLayout.S(140, scale), DpiLayout.S(46, scale), DpiLayout.S(190, scale), DpiLayout.S(22, scale));

            _swatchPreview = new Panel();
            _swatchPreview.BackColor = EccentricUiTheme.Current.Grape;
            _swatchPreview.SetBounds(DpiLayout.S(344, scale), DpiLayout.S(44, scale), DpiLayout.S(38, scale), DpiLayout.S(24, scale));
            _swatchPreview.Visible = false;

            _tbInput = new TextBox();
            _tbInput.Multiline = true;
            _tbInput.BorderStyle = BorderStyle.FixedSingle;
            _tbInput.SetBounds(DpiLayout.S(16, scale), DpiLayout.S(78, scale), DpiLayout.S(368, scale), DpiLayout.S(78, scale));

            _lblHint = new Label();
            _lblHint.Text = "Enter note text to pin on screen.";
            _lblHint.Tag = "muted";
            _lblHint.SetBounds(DpiLayout.S(16, scale), DpiLayout.S(162, scale), DpiLayout.S(368, scale), DpiLayout.S(20, scale));

            ThemedButton btnOk = new ThemedButton("Pin Card", ButtonVariant.Primary);
            btnOk.GlyphName = "action-pin";
            btnOk.GlyphSize = DpiLayout.S(16, scale);
            btnOk.Font = DpiLayout.UiFont(scale, 12f, true);
            btnOk.SetBounds(DpiLayout.S(186, scale), DpiLayout.S(190, scale), DpiLayout.S(106, scale), DpiLayout.S(30, scale));
            btnOk.Click += delegate
            {
                if (IsSwatch && string.IsNullOrEmpty(CardValue.Trim()))
                {
                    _lblHint.Text = "Please enter a hex color like #6B4E71.";
                    return;
                }
                DialogResult = DialogResult.OK;
                Close();
            };

            ThemedButton btnCancel = new ThemedButton("Cancel", ButtonVariant.Secondary);
            btnCancel.Font = DpiLayout.UiFont(scale, 12f, false);
            btnCancel.SetBounds(DpiLayout.S(298, scale), DpiLayout.S(190, scale), DpiLayout.S(86, scale), DpiLayout.S(30, scale));
            btnCancel.Click += delegate
            {
                DialogResult = DialogResult.Cancel;
                Close();
            };

            KeyDown += delegate(object s, KeyEventArgs ke)
            {
                if (ke.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };

            _rbSwatch.CheckedChanged += delegate
            {
                bool sw = _rbSwatch.Checked;
                _tbInput.Multiline = !sw;
                _tbInput.Height = DpiLayout.S(sw ? 28 : 78, scale);
                _swatchPreview.Visible = sw;
                _lblHint.Text = sw ? "Enter #RRGGBB or #AARRGGBB hex color." : "Enter note text to pin on screen.";
                if (sw && string.IsNullOrEmpty(_tbInput.Text.Trim()))
                {
                    _tbInput.Text = "#6B4E71";
                }
                UpdateSwatchPreview();
            };
            _tbInput.TextChanged += delegate { UpdateSwatchPreview(); };

            Controls.AddRange(new Control[] { lblTitle, _rbText, _rbSwatch, _swatchPreview, _tbInput, _lblHint, btnOk, btnCancel });
            EccentricUiTheme.ApplyToForm(this, EccentricUiTheme.Current);
        }

        public bool IsSwatch { get { return _rbSwatch.Checked; } }
        public string CardValue { get { return _tbInput.Text ?? ""; } }

        private void UpdateSwatchPreview()
        {
            if (!_rbSwatch.Checked) return;
            int argb;
            bool hasAlpha;
            string err;
            if (AnnotationPlanParser.ParseColorHex((_tbInput.Text ?? "").Trim(), out argb, out hasAlpha, out err))
            {
                _swatchPreview.BackColor = Color.FromArgb(255, Color.FromArgb(argb));
            }
        }
    }
}
