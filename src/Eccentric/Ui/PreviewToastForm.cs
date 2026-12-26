using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    public sealed class PreviewToastForm : Form
    {
        private const int WS_EX_NOACTIVATE = 0x08000000;
        public const int DefaultPreviewDurationMs = 6000;

        private readonly Bitmap _captureBitmap;
        private readonly Bitmap _thumbBitmap;
        private string _savedFilePath;
        private string _statusText;
        private readonly string _metaText;
        private readonly float _scale;
        private readonly Timer _countdownTimer;
        private readonly int _totalDurationMs;
        private readonly EventHandler _onThemeChanged;
        private readonly PictureBox _thumbBox;
        private readonly ThemedButton _btnSaveOrFolder;
        private readonly Rectangle _titleRect;
        private readonly Rectangle _metaRect;
        private readonly Rectangle _progressRect;

        private int _remainingMs;
        private bool _hovering;
        private bool _oleDragging;
        private bool _dragPending;
        private bool _dialogOpen;
        private Point _dragStartScreen;
        private string _lazyDragPngPath;

        public Action<Bitmap, string> OnPinClicked;
        public Action<Bitmap, string> OnEditClicked;
        public Action<Bitmap, string> OnOcrClicked;

        public PreviewToastForm(Bitmap captureBitmap, string statusText, string savedFilePath)
            : this(captureBitmap, statusText, savedFilePath, ResolveDurationFromSettings())
        {
        }

        public PreviewToastForm(Bitmap captureBitmap, string statusText, string savedFilePath, int durationMs)
        {
            if (captureBitmap == null) throw new ArgumentNullException("captureBitmap");

            _captureBitmap = ImageFileCodec.CloneClean32bppArgb(captureBitmap);
            _savedFilePath = savedFilePath;
            _statusText = string.IsNullOrEmpty(statusText) ? "Capture ready" : statusText;
            _metaText = string.Format(
                CultureInfo.InvariantCulture,
                "{0} \u00D7 {1} px  \u2022  Drag thumbnail to drop PNG",
                _captureBitmap.Width,
                _captureBitmap.Height);
            _totalDurationMs = durationMs < 0 ? DefaultPreviewDurationMs : durationMs;
            _remainingMs = _totalDurationMs;

            AutoScaleMode = AutoScaleMode.None;
            _scale = DpiLayout.ScaleForForm(this);
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;

            Text = EditionProfile.Eccentric.DisplayName + " — Capture Preview";
            FormBorderStyle = FormBorderStyle.None;
            Font = DpiLayout.UiFont(_scale, 12f, false);
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw,
                true);

            int pad = S(12);
            int thumbW = S(116);
            int thumbH = S(80);
            int colX = pad + thumbW + S(12);
            int btnY = pad + S(50);
            int btnH = S(28);
            int gap = S(5);

            _thumbBitmap = BuildScaledThumbnail(_captureBitmap, thumbW, thumbH);
            _thumbBox = new PictureBox();
            _thumbBox.Image = _thumbBitmap;
            _thumbBox.SizeMode = PictureBoxSizeMode.CenterImage;
            _thumbBox.SetBounds(pad, pad, thumbW, thumbH);
            _thumbBox.Cursor = Cursors.Hand;
            _thumbBox.Paint += delegate(object s, PaintEventArgs pe)
            {
                using (Pen pen = new Pen(EccentricUiTheme.Current.Slate))
                {
                    pe.Graphics.DrawRectangle(pen, 0, 0, _thumbBox.Width - 1, _thumbBox.Height - 1);
                }
            };
            AttachDragSource(_thumbBox);

            ThemedButton btnPin = CreateActionButton("Pin", "Pin to screen", ButtonVariant.Primary, "action-pin", 15);
            btnPin.SetBounds(colX, btnY, S(64), btnH);
            btnPin.Click += delegate
            {
                if (OnPinClicked != null)
                {
                    OnPinClicked(_captureBitmap, _savedFilePath);
                }
                Close();
            };

            ThemedButton btnCopy = CreateActionButton("Copy", "Copy image to clipboard", ButtonVariant.Secondary, "action-copy", 15);
            btnCopy.SetBounds(btnPin.Right + gap, btnY, S(72), btnH);
            btnCopy.Click += delegate
            {
                ClipboardWriteResult r = ClipboardService.WriteImage(_captureBitmap);
                _statusText = r.Ok ? "Copied image to clipboard" : ("Copy failed: " + r.Message);
                Invalidate();
            };

            ThemedButton btnEdit = CreateActionButton("Edit", "Re-open in annotation overlay", ButtonVariant.Secondary, "action-beautify", 15);
            btnEdit.SetBounds(btnCopy.Right + gap, btnY, S(66), btnH);
            btnEdit.Click += delegate
            {
                if (OnEditClicked != null)
                {
                    OnEditClicked(_captureBitmap, _savedFilePath);
                }
                Close();
            };

            ThemedButton btnOcr = CreateActionButton("OCR", "Extract text (OCR)", ButtonVariant.Secondary, "action-ocr", 15);
            btnOcr.SetBounds(btnEdit.Right + gap, btnY, S(68), btnH);
            btnOcr.Click += delegate
            {
                string targetPath = !string.IsNullOrEmpty(_savedFilePath) && File.Exists(_savedFilePath)
                    ? _savedFilePath
                    : EnsureDragPngPath();
                if (OnOcrClicked != null)
                {
                    OnOcrClicked(_captureBitmap, targetPath);
                }
                else if (!string.IsNullOrEmpty(targetPath) && File.Exists(targetPath))
                {
                    string packsDir = Path.Combine(EccentricSettings.Current.ProfileRoot, "packs");
                    string ocrPack = OfflineProviderPack.ResolvePackDir(null, "ocr_text");
                    if (string.IsNullOrEmpty(ocrPack)) ocrPack = Path.Combine(packsDir, "ocr_tesseract");
                    string barPack = OfflineProviderPack.ResolvePackDir(null, "barcode");
                    if (string.IsNullOrEmpty(barPack)) barPack = Path.Combine(packsDir, "barcode_zbar");
                    OcrReviewForm review = new OcrReviewForm(targetPath, ocrPack, barPack, null);
                    review.Show();
                }
                else
                {
                    MessageBox.Show(
                        this,
                        "Unable to prepare temporary PNG for offline OCR review.",
                        EditionProfile.Eccentric.DisplayName,
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            };

            bool hasSaved = !string.IsNullOrEmpty(_savedFilePath);
            _btnSaveOrFolder = CreateActionButton(
                hasSaved ? "Folder" : "Save",
                hasSaved ? "Open containing folder in Explorer" : "Save capture as PNG...",
                ButtonVariant.Secondary,
                "action-saveas",
                15);
            _btnSaveOrFolder.SetBounds(btnOcr.Right + gap, btnY, S(78), btnH);
            _btnSaveOrFolder.Click += delegate
            {
                if (!string.IsNullOrEmpty(_savedFilePath))
                {
                    OpenSavedFolderInExplorer();
                }
                else
                {
                    SaveCaptureAsPng();
                }
            };

            int contentW = _btnSaveOrFolder.Right + pad;
            int closeSize = S(24);
            ThemedButton btnDismiss = CreateActionButton("", "Dismiss", ButtonVariant.Ghost, "action-close", 13);
            btnDismiss.SetBounds(contentW - pad - closeSize, pad - S(2), closeSize, closeSize);
            btnDismiss.Click += delegate { Close(); };

            _titleRect = new Rectangle(colX, pad - S(1), Math.Max(S(80), btnDismiss.Left - colX - S(6)), S(22));
            _metaRect = new Rectangle(colX, pad + S(22), Math.Max(S(80), contentW - colX - pad), S(24));

            int progH = S(3);
            int progInset = S(8);
            int contentH = pad + thumbH + pad + progH + S(2);
            _progressRect = new Rectangle(progInset, contentH - progH - S(2), Math.Max(1, contentW - progInset * 2), progH);

            Controls.AddRange(new Control[]
            {
                _thumbBox, btnPin, btnCopy, btnEdit, btnOcr, _btnSaveOrFolder, btnDismiss
            });

            ClientSize = new Size(contentW, contentH);
            Location = new Point(wa.Right - Width - S(12), wa.Bottom - Height - S(12));

            ApplyCurrentTheme();
            _onThemeChanged = delegate
            {
                if (IsDisposed) return;
                if (InvokeRequired)
                {
                    try { BeginInvoke(new Action(ApplyCurrentTheme)); } catch { }
                    return;
                }
                ApplyCurrentTheme();
            };
            EccentricUiTheme.ThemeChanged += _onThemeChanged;

            _countdownTimer = new Timer();
            _countdownTimer.Interval = 100;
            _countdownTimer.Tick += OnCountdownTick;
            if (_totalDurationMs > 0)
            {
                _countdownTimer.Start();
            }
        }

        public bool IsPausedOnHover
        {
            get { return _hovering; }
        }

        public int RemainingMilliseconds
        {
            get { return _remainingMs; }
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
                return cp;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            EccentricPalette p = EccentricUiTheme.Current;
            g.Clear(p.Background);

            int rad = S(8);
            Rectangle card = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
            Theme.FillRounded(g, card, rad, p.Background);
            Theme.DrawRounded(g, card, rad, p.Slate);

            TextRenderer.DrawText(
                g,
                _statusText,
                DpiLayout.UiFont(_scale, 13f, true),
                _titleRect,
                p.Lavender,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            TextRenderer.DrawText(
                g,
                _metaText,
                DpiLayout.UiFont(_scale, 11.5f, false),
                _metaRect,
                p.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (_totalDurationMs > 0 && _progressRect.Width > 0 && _progressRect.Height > 0)
            {
                using (SolidBrush track = new SolidBrush(p.Charcoal))
                {
                    g.FillRectangle(track, _progressRect);
                }
                int fillW = (int)Math.Round(_progressRect.Width * ((double)_remainingMs / _totalDurationMs));
                fillW = Math.Max(0, Math.Min(_progressRect.Width, fillW));
                if (fillW > 0)
                {
                    using (SolidBrush fill = new SolidBrush(_hovering ? p.GrapeLight : p.Grape))
                    {
                        g.FillRectangle(fill, _progressRect.X, _progressRect.Y, fillW, _progressRect.Height);
                    }
                }
            }
        }

        public bool StartOleDragDrop()
        {
            string pngPath = EnsureDragPngPath();
            if (string.IsNullOrEmpty(pngPath) || !File.Exists(pngPath))
            {
                return false;
            }

            _oleDragging = true;
            try
            {
                DoDragDrop(new DataObject(DataFormats.FileDrop, new string[] { pngPath }), DragDropEffects.Copy);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                _oleDragging = false;
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EccentricUiTheme.ThemeChanged -= _onThemeChanged;
            _countdownTimer.Stop();
            _countdownTimer.Dispose();
            if (_thumbBox != null)
            {
                _thumbBox.Image = null;
            }
            if (_thumbBitmap != null)
            {
                _thumbBitmap.Dispose();
            }
            if (_captureBitmap != null)
            {
                _captureBitmap.Dispose();
            }
            base.OnFormClosed(e);
        }

        private void ApplyCurrentTheme()
        {
            EccentricPalette p = EccentricUiTheme.Current;
            EccentricUiTheme.ApplyToForm(this, p);
            if (_thumbBox != null)
            {
                _thumbBox.BackColor = p.Surface;
                _thumbBox.Invalidate();
            }
            Invalidate();
        }

        private void OnCountdownTick(object sender, EventArgs e)
        {
            if (IsDisposed || _totalDurationMs <= 0) return;

            Point localCursor = PointToClient(Cursor.Position);
            bool mouseInside = ClientRectangle.Contains(localCursor);
            bool prevHover = _hovering;
            _hovering = mouseInside || _oleDragging || _dragPending || _dialogOpen;

            if (_hovering)
            {
                if (!prevHover) Invalidate(_progressRect);
                return;
            }

            _remainingMs -= _countdownTimer.Interval;
            if (_remainingMs <= 0)
            {
                _remainingMs = 0;
                _countdownTimer.Stop();
                Close();
                return;
            }

            Invalidate(_progressRect);
        }

        private void AttachDragSource(Control ctrl)
        {
            ctrl.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    _dragPending = true;
                    _dragStartScreen = Control.MousePosition;
                }
            };
            ctrl.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (!_dragPending) return;
                Point cur = Control.MousePosition;
                if (Math.Abs(cur.X - _dragStartScreen.X) >= SystemInformation.DragSize.Width / 2
                    || Math.Abs(cur.Y - _dragStartScreen.Y) >= SystemInformation.DragSize.Height / 2)
                {
                    _dragPending = false;
                    StartOleDragDrop();
                }
            };
            ctrl.MouseUp += delegate
            {
                _dragPending = false;
            };
        }

        private void SaveCaptureAsPng()
        {
            _dialogOpen = true;
            try
            {
                using (SaveFileDialog dlg = new SaveFileDialog())
                {
                    dlg.Filter = "PNG image (*.png)|*.png";
                    dlg.DefaultExt = "png";
                    dlg.FileName = PathSafety.ExpandFilenameTemplate(
                        EccentricSettings.Current.FilenameTemplate,
                        DateTime.Now,
                        _captureBitmap.Width,
                        _captureBitmap.Height,
                        1,
                        "eccentric");
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;

                    byte[] bytes = EccentricCaptureHandoff.EncodeCleanPngBytes(_captureBitmap);
                    string err;
                    if (PathSafety.AtomicWriteBytes(dlg.FileName, bytes, true, out err))
                    {
                        _savedFilePath = dlg.FileName;
                        _statusText = "Saved: " + Path.GetFileName(_savedFilePath);
                        _btnSaveOrFolder.Text = "Folder";
                        _btnSaveOrFolder.Hint = "Open containing folder in Explorer";
                        Invalidate();
                    }
                    else
                    {
                        MessageBox.Show(this, err ?? "Unable to save PNG.", EditionProfile.Eccentric.DisplayName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
            }
            finally
            {
                _dialogOpen = false;
            }
        }

        private void OpenSavedFolderInExplorer()
        {
            if (string.IsNullOrEmpty(_savedFilePath)) return;

            string resolved;
            string err;
            if (!PathSafety.TryResolveLocalPath(_savedFilePath, out resolved, out err))
            {
                return;
            }

            try
            {
                if (File.Exists(resolved))
                {
                    Process.Start("explorer.exe", "/select,\"" + resolved + "\"");
                }
                else
                {
                    string dir = Path.GetDirectoryName(resolved);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        Process.Start("explorer.exe", "\"" + dir + "\"");
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private string EnsureDragPngPath()
        {
            if (!string.IsNullOrEmpty(_savedFilePath) && File.Exists(_savedFilePath))
            {
                string ext = Path.GetExtension(_savedFilePath);
                if (string.Equals(ext, ".png", StringComparison.OrdinalIgnoreCase))
                {
                    return _savedFilePath;
                }
            }

            if (!string.IsNullOrEmpty(_lazyDragPngPath) && File.Exists(_lazyDragPngPath))
            {
                return _lazyDragPngPath;
            }

            string cacheRoot = EccentricCaptureHandoff.GetLazyCacheRoot(null);
            byte[] pngBytes = EccentricCaptureHandoff.EncodeCleanPngBytes(_captureBitmap);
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
                _captureBitmap.Width,
                _captureBitmap.Height,
                EditionProfile.Eccentric.Id,
                ResourceBudgets.DefaultLeaseMinutes,
                false,
                out entry,
                out code,
                out err))
            {
                _lazyDragPngPath = entry.Path;
                return _lazyDragPngPath;
            }

            return null;
        }

        private ThemedButton CreateActionButton(string text, string hint, ButtonVariant variant, string glyphName, int glyphPx)
        {
            ThemedButton b = new ThemedButton(text, variant);
            b.Hint = hint;
            b.GlyphName = glyphName;
            b.GlyphSize = S(glyphPx);
            b.Font = DpiLayout.UiFont(_scale, 11.5f, variant == ButtonVariant.Primary);
            return b;
        }

        private int S(int v)
        {
            return DpiLayout.S(v, _scale);
        }

        private static Bitmap BuildScaledThumbnail(Bitmap src, int maxW, int maxH)
        {
            double scale = Math.Min((double)maxW / Math.Max(1, src.Width), (double)maxH / Math.Max(1, src.Height));
            int tw = Math.Max(1, (int)Math.Round(src.Width * scale));
            int th = Math.Max(1, (int)Math.Round(src.Height * scale));
            Bitmap thumb = new Bitmap(tw, th, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(thumb))
            {
                g.CompositingMode = CompositingMode.SourceCopy;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, tw, th), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
            }
            return thumb;
        }

        public static int ResolveDurationFromSettings()
        {
            try
            {
                string cfgPath = EccentricSettings.Current.ConfigPath;
                if (!string.IsNullOrEmpty(cfgPath) && File.Exists(cfgPath))
                {
                    IniFile ini = IniFile.Load(cfgPath);
                    int ms = ini.GetInt("Preview", "DurationMs", DefaultPreviewDurationMs);
                    if (ms >= 0 && ms <= 60000)
                    {
                        return ms;
                    }
                }
            }
            catch (Exception)
            {
            }
            return DefaultPreviewDurationMs;
        }
    }
}
