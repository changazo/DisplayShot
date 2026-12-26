using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    /// <summary>
    /// Visible, user-initiated Selected-Region Recording HUD (REC-01..REC-06).
    /// Always floats outside the recording region with a visible indicator; never unattended,
    /// zero audio recording, zero keylogging, optional region-scoped click indicator & live ink.
    /// </summary>
    internal sealed class RecordForm : Form
    {
        readonly Rectangle captureRegion;
        readonly RecordingBudget budget = new RecordingBudget();
        readonly Timer frameTimer = new Timer();
        readonly Stopwatch elapsed = new Stopwatch();
        readonly List<AnimatedFrame> frames = new List<AnimatedFrame>();
        readonly List<ScopedClickIndicator> clicks = new List<ScopedClickIndicator>();
        readonly List<TimedLiveAnnotation> liveMarks = new List<TimedLiveAnnotation>();
        readonly float scale;
        readonly EventHandler onThemeChanged;

        readonly StatusBadge statusBadge;
        readonly Label lblIndicator = new Label();
        readonly ComboBox cmbFormat = new ComboBox();
        readonly NumericUpDown numFps = new NumericUpDown();
        readonly CheckBox chkClicks = new CheckBox();
        readonly CheckBox chkFadeInk = new CheckBox();
        readonly ThemedButton btnStartStop;
        readonly ThemedButton btnCancel;
        readonly ThemedButton btnAddMark;
        readonly ThemedButton btnCopyPath;
        readonly ThemedButton btnTrim;
        readonly ThemedButton btnCrop;
        readonly ThemedButton btnConvert;

        bool recording;
        int droppedFrames;
        string lastSavedPath;

        public RecordForm(Rectangle regionScreenPhysical)
        {
            captureRegion = regionScreenPhysical;
            AutoScaleMode = AutoScaleMode.None;
            scale = DpiLayout.ScaleForForm(this);

            Text = "DisplayShot Eccentric - Region Recorder";
            Font = DpiLayout.UiFont(scale, 12f, false);
            TopMost = true;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            ClientSize = DpiLayout.Sz(488, 212, scale);
            StartPosition = FormStartPosition.Manual;

            statusBadge = new StatusBadge("READY", BadgeTone.Neutral, false);
            btnStartStop = new ThemedButton("Start Recording", ButtonVariant.Primary);
            btnAddMark = new ThemedButton("Live Mark", ButtonVariant.Secondary);
            btnCopyPath = new ThemedButton("Copy Path", ButtonVariant.Secondary);
            btnCancel = new ThemedButton("Cancel", ButtonVariant.Secondary);
            btnTrim = new ThemedButton("Trim...", ButtonVariant.Secondary);
            btnCrop = new ThemedButton("Crop...", ButtonVariant.Secondary);
            btnConvert = new ThemedButton("MP4 -> GIF...", ButtonVariant.Secondary);

            Rectangle mon = Native.MonitorBounds(new Point(regionScreenPhysical.Left, regionScreenPhysical.Bottom));
            int top = regionScreenPhysical.Bottom + DpiLayout.S(10, scale) + Height <= mon.Bottom
                ? regionScreenPhysical.Bottom + DpiLayout.S(10, scale)
                : Math.Max(mon.Top + DpiLayout.S(8, scale), regionScreenPhysical.Top - Height - DpiLayout.S(10, scale));
            Location = new Point(Math.Max(mon.Left + DpiLayout.S(8, scale), regionScreenPhysical.Left), top);

            BuildUi();
            ApplyCurrentTheme();

            onThemeChanged = delegate
            {
                if (IsDisposed) return;
                if (InvokeRequired)
                {
                    try { BeginInvoke(new Action(ApplyCurrentTheme)); } catch { }
                    return;
                }
                ApplyCurrentTheme();
            };
            EccentricUiTheme.ThemeChanged += onThemeChanged;

            frameTimer.Tick += delegate { OnFrameTick(); };
        }

        void BuildUi()
        {
            statusBadge.Font = DpiLayout.UiFont(scale, 11.5f, true);
            statusBadge.SetBounds(S(10), S(10), S(82), S(24));

            lblIndicator.SetBounds(S(98), S(10), S(380), S(24));
            lblIndicator.Font = DpiLayout.UiFont(scale, 12f, true);
            lblIndicator.Tag = "accent";
            lblIndicator.AutoEllipsis = true;
            lblIndicator.UseMnemonic = false;
            lblIndicator.TextAlign = ContentAlignment.MiddleLeft;
            lblIndicator.Text = "No audio | Region " + captureRegion.Width + "x" + captureRegion.Height + " | Max " + budget.MaxDurationSeconds + "s";

            Label lFmt = new Label();
            lFmt.Text = "Format:";
            lFmt.Tag = "muted";
            lFmt.TextAlign = ContentAlignment.MiddleLeft;
            lFmt.SetBounds(S(10), S(44), S(54), S(24));

            cmbFormat.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbFormat.Font = DpiLayout.UiFont(scale, 12f, false);
            cmbFormat.Items.AddRange(new[] { "GIF (built-in)", "MP4 (native / vetted pack)" });
            cmbFormat.SelectedIndex = 0;
            cmbFormat.SetBounds(S(66), S(44), S(182), S(24));

            Label lFps = new Label();
            lFps.Text = "FPS:";
            lFps.Tag = "muted";
            lFps.TextAlign = ContentAlignment.MiddleLeft;
            lFps.SetBounds(S(260), S(44), S(34), S(24));

            numFps.Minimum = 2;
            numFps.Maximum = 20;
            numFps.Value = 10;
            numFps.Font = DpiLayout.UiFont(scale, 12f, false);
            numFps.SetBounds(S(296), S(44), S(58), S(24));

            chkClicks.Text = "Scoped click rings (region only, no keylogging)";
            chkClicks.Font = DpiLayout.UiFont(scale, 12f, false);
            chkClicks.SetBounds(S(10), S(78), S(468), S(22));

            chkFadeInk.Text = "Fading live ink (P3-02: decays over 15 frames; unchecked = persistent)";
            chkFadeInk.Font = DpiLayout.UiFont(scale, 12f, false);
            chkFadeInk.Checked = true;
            chkFadeInk.SetBounds(S(10), S(102), S(468), S(22));

            ConfigureBtn(btnStartStop, 10, 132, 158, "action-record", 16, true);
            btnStartStop.Hint = "Start or stop selected-region recording (no audio)";
            btnStartStop.Click += delegate { ToggleRecording(); };

            ConfigureBtn(btnAddMark, 174, 132, 98, null, 16, false);
            btnAddMark.Hint = "Place numbered live annotation marker";
            btnAddMark.Click += delegate { AddLiveMarker(); };

            ConfigureBtn(btnCopyPath, 278, 132, 114, "action-copy", 15, false);
            btnCopyPath.Hint = "Copy last saved media path to clipboard";
            btnCopyPath.Enabled = false;
            btnCopyPath.Click += delegate { CopyLastSavedPath(); };

            ConfigureBtn(btnCancel, 398, 132, 80, null, 16, false);
            btnCancel.Hint = "Cancel recording and close HUD";
            btnCancel.Click += delegate { CancelRecording(); };

            ConfigureBtn(btnTrim, 10, 170, 106, null, 16, false);
            btnTrim.Hint = "Trim head or tail interval without overwriting original";
            btnTrim.Click += delegate { TrimLastOrChosen(); };

            ConfigureBtn(btnCrop, 122, 170, 106, null, 16, false);
            btnCrop.Hint = "Spatially crop recorded GIF or MP4 without overwriting original";
            btnCrop.Click += delegate { CropLastOrChosen(); };

            ConfigureBtn(btnConvert, 234, 170, 136, null, 16, false);
            btnConvert.Hint = "Convert an MP4 video to an animated GIF";
            btnConvert.Click += delegate { ConvertMp4Dialog(); };

            Controls.AddRange(new Control[]
            {
                statusBadge, lblIndicator, lFmt, cmbFormat, lFps, numFps, chkClicks, chkFadeInk,
                btnStartStop, btnAddMark, btnCopyPath, btnCancel, btnTrim, btnCrop, btnConvert
            });
        }

        void ConfigureBtn(ThemedButton b, int x, int y, int w, string glyphName, int glyphPx, bool semibold)
        {
            b.Font = DpiLayout.UiFont(scale, 12f, semibold);
            b.GlyphName = glyphName;
            b.GlyphSize = S(glyphPx);
            b.SetBounds(S(x), S(y), S(w), S(30));
        }

        void ApplyCurrentTheme()
        {
            EccentricPalette p = EccentricUiTheme.Current;
            EccentricUiTheme.ApplyToForm(this, p);
            lblIndicator.ForeColor = recording ? p.Danger : p.Blush;
        }

        void SetStatusBadge(string text, BadgeTone tone, bool showDot)
        {
            statusBadge.Text = text;
            statusBadge.Tone = tone;
            statusBadge.ShowDot = showDot;
        }

        void UpdateLastSavedPath(string path)
        {
            lastSavedPath = path;
            btnCopyPath.Enabled = !string.IsNullOrEmpty(lastSavedPath);
        }

        void CopyLastSavedPath()
        {
            if (string.IsNullOrEmpty(lastSavedPath))
            {
                lblIndicator.Text = "No saved recording path to copy yet.";
                return;
            }
            ClipboardWriteResult r = ClipboardService.WriteText(lastSavedPath);
            lblIndicator.Text = r.Ok
                ? "Copied path: " + Path.GetFileName(lastSavedPath)
                : "Clipboard copy failed: " + r.Message;
        }

        void ToggleRecording()
        {
            if (!recording)
            {
                ClearFrames();
                clicks.Clear();
                liveMarks.Clear();
                droppedFrames = 0;
                recording = true;
                frameTimer.Interval = Math.Max(33, 1000 / (int)numFps.Value);
                elapsed.Reset();
                elapsed.Start();
                frameTimer.Start();
                btnStartStop.Text = "Stop & Save";
                btnStartStop.Variant = ButtonVariant.Danger;
                SetStatusBadge("REC", BadgeTone.Danger, true);
                lblIndicator.ForeColor = EccentricUiTheme.Current.Danger;
                lblIndicator.Text = "No audio | 0.0 s | 0 frames";
            }
            else
            {
                StopAndExport();
            }
        }

        void OnFrameTick()
        {
            if (!recording) return;
            if (elapsed.Elapsed.TotalSeconds >= budget.MaxDurationSeconds || frames.Count >= budget.MaxFrames)
            {
                StopAndExport();
                return;
            }
            try
            {
                using (Bitmap raw = DisplayShot.Capture.CaptureRegion(captureRegion))
                {
                    if (chkClicks.Checked && (Control.MouseButtons & MouseButtons.Left) != 0)
                    {
                        Point cur = Cursor.Position;
                        if (captureRegion.Contains(cur))
                        {
                            ScopedClickIndicator ci = new ScopedClickIndicator();
                            ci.LocalX = cur.X - captureRegion.X;
                            ci.LocalY = cur.Y - captureRegion.Y;
                            ci.FrameIndex = frames.Count;
                            clicks.Add(ci);
                        }
                    }

                    Bitmap composited = RecordingEngine.CompositeFrameOverlaysTimed(raw, frames.Count, clicks, liveMarks);
                    AnimatedFrame af = new AnimatedFrame();
                    af.Image = composited;
                    af.DelayMs = frameTimer.Interval;
                    frames.Add(af);
                }
                lblIndicator.Text = elapsed.Elapsed.TotalSeconds.ToString("0.0") + " s | " + frames.Count + " frames (dropped " + droppedFrames + ")";
            }
            catch
            {
                droppedFrames++;
            }
        }

        void AddLiveMarker()
        {
            // Explicit visible live annotation marker placed at cursor (if inside region) or center (REC-04 / P3-02)
            Point cur = Cursor.Position;
            int lx = captureRegion.Contains(cur) ? (cur.X - captureRegion.X) : Math.Max(16, captureRegion.Width / 2);
            int ly = captureRegion.Contains(cur) ? (cur.Y - captureRegion.Y) : Math.Max(16, captureRegion.Height / 2);

            AnnotationObject m = new AnnotationObject();
            m.Id = "live_" + (liveMarks.Count + 1);
            m.Kind = AnnotationKind.Step;
            m.X = lx;
            m.Y = ly;
            m.StepNumber = liveMarks.Count + 1;
            m.ColorArgb = Color.FromArgb(255, 0xED, 0x1C, 0x24).ToArgb();
            m.ColorHex = "#ED1C24";
            m.FontSizePx = 18;

            TimedLiveAnnotation timed = new TimedLiveAnnotation();
            timed.Object = m;
            timed.StartFrame = frames.Count;
            timed.FadeDurationFrames = 15;
            timed.Persistent = !chkFadeInk.Checked;
            liveMarks.Add(timed);
            lblIndicator.Text = (timed.Persistent ? "Persistent" : "Fading") + " live mark #" + liveMarks.Count + " placed at (" + lx + ", " + ly + ")";
        }

        void CropLastOrChosen()
        {
            string target = lastSavedPath;
            if (string.IsNullOrEmpty(target) || !File.Exists(target))
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Filter = "Recorded Media (*.gif;*.mp4)|*.gif;*.mp4";
                    if (ofd.ShowDialog(this) != DialogResult.OK) return;
                    target = ofd.FileName;
                }
            }

            int srcW = Math.Max(16, captureRegion.Width);
            int srcH = Math.Max(16, captureRegion.Height);
            if (string.Equals(Path.GetExtension(target), ".gif", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using (Image img = Image.FromFile(target))
                    {
                        if (img.Width > 0 && img.Height > 0)
                        {
                            srcW = img.Width;
                            srcH = img.Height;
                        }
                    }
                }
                catch { }
            }

            IntRect cropRect;
            if (!PromptCropRect(srcW, srcH, out cropRect)) return;

            string outPath = PathSafety.UniquePath(Path.GetDirectoryName(target), Path.GetFileNameWithoutExtension(target) + "_cropped", Path.GetExtension(target));
            string packDir = Path.Combine(EccentricSettings.Current.ProfileRoot, "packs", "media-mp4");
            ArtifactReceipt receipt;
            RecordingMetrics metrics;
            string code, err;
            if (RecordingEngine.TryCropMedia(target, cropRect, packDir, outPath, false, out receipt, out metrics, out code, out err))
            {
                UpdateLastSavedPath(receipt.Path);
                SetStatusBadge("SAVED", BadgeTone.Success, false);
                lblIndicator.ForeColor = EccentricUiTheme.Current.Blush;
                lblIndicator.Text = "Cropped (original preserved): " + Path.GetFileName(receipt.Path);
            }
            else
            {
                MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        bool PromptCropRect(int maxWidth, int maxHeight, out IntRect cropRect)
        {
            int safeW = Math.Max(16, maxWidth);
            int safeH = Math.Max(16, maxHeight);
            int defaultW = Math.Max(16, safeW / 2);
            int defaultH = Math.Max(16, safeH / 2);
            cropRect = new IntRect(0, 0, defaultW, defaultH);

            using (Form dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                float ds = DpiLayout.ScaleForForm(dlg);
                dlg.Text = "Crop Recorded Media (P3-03)";
                dlg.Font = DpiLayout.UiFont(ds, 12f, false);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.ClientSize = DpiLayout.Sz(356, 194, ds);
                dlg.KeyPreview = true;

                Label lX = new Label();
                lX.Text = "X (px):";
                lX.TextAlign = ContentAlignment.MiddleLeft;
                lX.SetBounds(DpiLayout.S(14, ds), DpiLayout.S(16, ds), DpiLayout.S(64, ds), DpiLayout.S(24, ds));

                NumericUpDown nX = new NumericUpDown();
                nX.Minimum = 0;
                nX.Maximum = Math.Max(0, safeW - 1);
                nX.Value = 0;
                nX.SetBounds(DpiLayout.S(82, ds), DpiLayout.S(16, ds), DpiLayout.S(84, ds), DpiLayout.S(24, ds));

                Label lY = new Label();
                lY.Text = "Y (px):";
                lY.TextAlign = ContentAlignment.MiddleLeft;
                lY.SetBounds(DpiLayout.S(182, ds), DpiLayout.S(16, ds), DpiLayout.S(64, ds), DpiLayout.S(24, ds));

                NumericUpDown nY = new NumericUpDown();
                nY.Minimum = 0;
                nY.Maximum = Math.Max(0, safeH - 1);
                nY.Value = 0;
                nY.SetBounds(DpiLayout.S(250, ds), DpiLayout.S(16, ds), DpiLayout.S(88, ds), DpiLayout.S(24, ds));

                Label lW = new Label();
                lW.Text = "Width:";
                lW.TextAlign = ContentAlignment.MiddleLeft;
                lW.SetBounds(DpiLayout.S(14, ds), DpiLayout.S(52, ds), DpiLayout.S(64, ds), DpiLayout.S(24, ds));

                NumericUpDown nW = new NumericUpDown();
                nW.Minimum = 1;
                nW.Maximum = safeW;
                nW.Value = Math.Min(safeW, defaultW);
                nW.SetBounds(DpiLayout.S(82, ds), DpiLayout.S(52, ds), DpiLayout.S(84, ds), DpiLayout.S(24, ds));

                Label lH = new Label();
                lH.Text = "Height:";
                lH.TextAlign = ContentAlignment.MiddleLeft;
                lH.SetBounds(DpiLayout.S(182, ds), DpiLayout.S(52, ds), DpiLayout.S(64, ds), DpiLayout.S(24, ds));

                NumericUpDown nH = new NumericUpDown();
                nH.Minimum = 1;
                nH.Maximum = safeH;
                nH.Value = Math.Min(safeH, defaultH);
                nH.SetBounds(DpiLayout.S(250, ds), DpiLayout.S(52, ds), DpiLayout.S(88, ds), DpiLayout.S(24, ds));

                Label lNote = new Label();
                lNote.Text = "Re-encodes selected crop bounds (max " + safeW + "x" + safeH + "); original file is never overwritten.";
                lNote.Tag = "muted";
                lNote.SetBounds(DpiLayout.S(14, ds), DpiLayout.S(88, ds), DpiLayout.S(328, ds), DpiLayout.S(42, ds));

                ThemedButton ok = new ThemedButton("Crop", ButtonVariant.Primary);
                ok.Font = DpiLayout.UiFont(ds, 12f, true);
                ok.SetBounds(DpiLayout.S(164, ds), DpiLayout.S(146, ds), DpiLayout.S(84, ds), DpiLayout.S(30, ds));
                ok.Click += delegate { dlg.DialogResult = DialogResult.OK; dlg.Close(); };

                ThemedButton cancel = new ThemedButton("Cancel", ButtonVariant.Secondary);
                cancel.Font = DpiLayout.UiFont(ds, 12f, false);
                cancel.SetBounds(DpiLayout.S(256, ds), DpiLayout.S(146, ds), DpiLayout.S(86, ds), DpiLayout.S(30, ds));
                cancel.Click += delegate { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };

                dlg.KeyDown += delegate(object sender, KeyEventArgs ke)
                {
                    if (ke.KeyCode == Keys.Escape)
                    {
                        dlg.DialogResult = DialogResult.Cancel;
                        dlg.Close();
                        ke.Handled = true;
                    }
                    else if (ke.KeyCode == Keys.Enter && !cancel.Focused)
                    {
                        dlg.DialogResult = DialogResult.OK;
                        dlg.Close();
                        ke.Handled = true;
                    }
                };

                dlg.Controls.AddRange(new Control[] { lX, nX, lY, nY, lW, nW, lH, nH, lNote, ok, cancel });
                EccentricUiTheme.ApplyToForm(dlg, EccentricUiTheme.Current);

                EventHandler dlgTheme = delegate
                {
                    if (dlg.IsDisposed) return;
                    if (dlg.InvokeRequired)
                    {
                        try { dlg.BeginInvoke(new Action(delegate { if (!dlg.IsDisposed) EccentricUiTheme.ApplyToForm(dlg, EccentricUiTheme.Current); })); } catch { }
                        return;
                    }
                    EccentricUiTheme.ApplyToForm(dlg, EccentricUiTheme.Current);
                };
                EccentricUiTheme.ThemeChanged += dlgTheme;
                dlg.FormClosed += delegate { EccentricUiTheme.ThemeChanged -= dlgTheme; };

                if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                cropRect = new IntRect((int)nX.Value, (int)nY.Value, (int)nW.Value, (int)nH.Value);
                return cropRect.Width > 0 && cropRect.Height > 0;
            }
        }

        void StopAndExport()
        {
            recording = false;
            frameTimer.Stop();
            elapsed.Stop();
            btnStartStop.Text = "Start Recording";
            btnStartStop.Variant = ButtonVariant.Primary;
            lblIndicator.ForeColor = EccentricUiTheme.Current.Blush;

            if (frames.Count == 0)
            {
                SetStatusBadge("READY", BadgeTone.Neutral, false);
                lblIndicator.Text = "No frames recorded.";
                return;
            }
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                bool wantMp4 = cmbFormat.SelectedIndex == 1;
                dlg.Filter = wantMp4 ? "MP4 video (*.mp4)|*.mp4" : "Animated GIF (*.gif)|*.gif";
                dlg.DefaultExt = wantMp4 ? "mp4" : "gif";
                dlg.FileName = PathSafety.ExpandFilenameTemplate(EccentricSettings.Current.FilenameTemplate, DateTime.Now, captureRegion.Width, captureRegion.Height, 1, "eccentric");
                if (dlg.ShowDialog(this) != DialogResult.OK)
                {
                    SetStatusBadge("READY", BadgeTone.Neutral, false);
                    lblIndicator.Text = "Save canceled (" + frames.Count + " frames recorded).";
                    return;
                }

                ArtifactReceipt receipt;
                RecordingMetrics metrics;
                string code, err;
                if (!wantMp4)
                {
                    if (RecordingEngine.TryEncodeGif(frames, dlg.FileName, true, budget, out receipt, out metrics, out code, out err))
                    {
                        UpdateLastSavedPath(receipt.Path);
                        SetStatusBadge("SAVED", BadgeTone.Success, false);
                        lblIndicator.Text = "Saved GIF: " + Path.GetFileName(receipt.Path) + " (" + receipt.Bytes + " bytes)";
                    }
                    else
                    {
                        SetStatusBadge("READY", BadgeTone.Neutral, false);
                        MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    }
                }
                else
                {
                    string tmpDir = Path.Combine(Path.GetTempPath(), "ds-rec-frames-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(tmpDir);
                    try
                    {
                        List<string> paths = new List<string>();
                        for (int i = 0; i < frames.Count; i++)
                        {
                            string p = Path.Combine(tmpDir, "f_" + i.ToString("00000") + ".png");
                            frames[i].Image.Save(p, System.Drawing.Imaging.ImageFormat.Png);
                            paths.Add(p);
                        }
                        string packDir = Path.Combine(EccentricSettings.Current.ProfileRoot, "packs", "media-mp4");
                        if (RecordingEngine.TryEncodeMp4FromFrameFiles(paths, (int)numFps.Value, packDir, dlg.FileName, true, budget, out receipt, out metrics, out code, out err))
                        {
                            UpdateLastSavedPath(receipt.Path);
                            SetStatusBadge("SAVED", BadgeTone.Success, false);
                            lblIndicator.Text = "Saved MP4: " + Path.GetFileName(receipt.Path) + " (" + receipt.Bytes + " bytes)";
                        }
                        else
                        {
                            SetStatusBadge("READY", BadgeTone.Neutral, false);
                            MessageBox.Show(this, "MP4 unavailable (" + code + "): " + err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }
                    finally { try { Directory.Delete(tmpDir, true); } catch { } }
                }
            }
        }

        void CancelRecording()
        {
            recording = false;
            frameTimer.Stop();
            elapsed.Stop();
            ClearFrames();
            Close();
        }

        void TrimLastOrChosen()
        {
            string target = lastSavedPath;
            if (string.IsNullOrEmpty(target) || !File.Exists(target))
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Filter = "Recorded Media (*.gif;*.mp4)|*.gif;*.mp4";
                    if (ofd.ShowDialog(this) != DialogResult.OK) return;
                    target = ofd.FileName;
                }
            }

            int defaultEndMs = 2000;
            string ext = Path.GetExtension(target).ToLowerInvariant();
            if (ext == ".gif")
            {
                try
                {
                    List<AnimatedFrame> decoded = Gif89aCodec.DecodeFrames(target, 1800);
                    int total = 0;
                    for (int i = 0; i < decoded.Count; i++)
                    {
                        total += Math.Max(20, decoded[i].DelayMs);
                        decoded[i].Dispose();
                    }
                    if (total > 0) defaultEndMs = total;
                }
                catch { }
            }

            int startMs, endMs;
            if (!PromptTrimInterval(defaultEndMs, out startMs, out endMs)) return;

            string outPath = PathSafety.UniquePath(Path.GetDirectoryName(target), Path.GetFileNameWithoutExtension(target) + "_trimmed", Path.GetExtension(target));
            string packDir = Path.Combine(EccentricSettings.Current.ProfileRoot, "packs", "media-mp4");
            ArtifactReceipt receipt;
            RecordingMetrics metrics;
            string code, err;
            if (RecordingEngine.TryTrimMedia(target, startMs, endMs, packDir, outPath, false, out receipt, out metrics, out code, out err))
            {
                UpdateLastSavedPath(receipt.Path);
                SetStatusBadge("SAVED", BadgeTone.Success, false);
                lblIndicator.ForeColor = EccentricUiTheme.Current.Blush;
                lblIndicator.Text = "Trimmed [" + startMs + ".." + endMs + "ms]: " + Path.GetFileName(receipt.Path);
            }
            else
            {
                MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        bool PromptTrimInterval(int maxSuggestedMs, out int startMs, out int endMs)
        {
            startMs = 0;
            endMs = Math.Max(100, maxSuggestedMs);
            using (Form dlg = new Form())
            {
                dlg.AutoScaleMode = AutoScaleMode.None;
                float ds = DpiLayout.ScaleForForm(dlg);
                dlg.Text = "Trim Head / Tail Interval (REC-05)";
                dlg.Font = DpiLayout.UiFont(ds, 12f, false);
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.ClientSize = DpiLayout.Sz(356, 174, ds);
                dlg.KeyPreview = true;

                Label l1 = new Label();
                l1.Text = "Start (ms):";
                l1.TextAlign = ContentAlignment.MiddleLeft;
                l1.SetBounds(DpiLayout.S(14, ds), DpiLayout.S(16, ds), DpiLayout.S(92, ds), DpiLayout.S(24, ds));

                NumericUpDown nStart = new NumericUpDown();
                nStart.Minimum = 0;
                nStart.Maximum = 60000;
                nStart.Increment = 100;
                nStart.Value = 0;
                nStart.SetBounds(DpiLayout.S(114, ds), DpiLayout.S(16, ds), DpiLayout.S(108, ds), DpiLayout.S(24, ds));

                Label l2 = new Label();
                l2.Text = "End (ms):";
                l2.TextAlign = ContentAlignment.MiddleLeft;
                l2.SetBounds(DpiLayout.S(14, ds), DpiLayout.S(52, ds), DpiLayout.S(92, ds), DpiLayout.S(24, ds));

                NumericUpDown nEnd = new NumericUpDown();
                nEnd.Minimum = 100;
                nEnd.Maximum = 60000;
                nEnd.Increment = 100;
                nEnd.Value = Math.Min(60000, Math.Max(100, maxSuggestedMs));
                nEnd.SetBounds(DpiLayout.S(114, ds), DpiLayout.S(52, ds), DpiLayout.S(108, ds), DpiLayout.S(24, ds));

                Label lNote = new Label();
                lNote.Text = "Re-encodes selected interval; original file is never overwritten.";
                lNote.Tag = "muted";
                lNote.SetBounds(DpiLayout.S(14, ds), DpiLayout.S(86, ds), DpiLayout.S(328, ds), DpiLayout.S(32, ds));

                ThemedButton ok = new ThemedButton("Trim", ButtonVariant.Primary);
                ok.Font = DpiLayout.UiFont(ds, 12f, true);
                ok.SetBounds(DpiLayout.S(164, ds), DpiLayout.S(128, ds), DpiLayout.S(84, ds), DpiLayout.S(30, ds));
                ok.Click += delegate { dlg.DialogResult = DialogResult.OK; dlg.Close(); };

                ThemedButton cancel = new ThemedButton("Cancel", ButtonVariant.Secondary);
                cancel.Font = DpiLayout.UiFont(ds, 12f, false);
                cancel.SetBounds(DpiLayout.S(256, ds), DpiLayout.S(128, ds), DpiLayout.S(86, ds), DpiLayout.S(30, ds));
                cancel.Click += delegate { dlg.DialogResult = DialogResult.Cancel; dlg.Close(); };

                dlg.KeyDown += delegate(object sender, KeyEventArgs ke)
                {
                    if (ke.KeyCode == Keys.Escape)
                    {
                        dlg.DialogResult = DialogResult.Cancel;
                        dlg.Close();
                        ke.Handled = true;
                    }
                    else if (ke.KeyCode == Keys.Enter && !cancel.Focused)
                    {
                        dlg.DialogResult = DialogResult.OK;
                        dlg.Close();
                        ke.Handled = true;
                    }
                };

                dlg.Controls.AddRange(new Control[] { l1, nStart, l2, nEnd, lNote, ok, cancel });
                EccentricUiTheme.ApplyToForm(dlg, EccentricUiTheme.Current);

                EventHandler dlgTheme = delegate
                {
                    if (dlg.IsDisposed) return;
                    if (dlg.InvokeRequired)
                    {
                        try { dlg.BeginInvoke(new Action(delegate { if (!dlg.IsDisposed) EccentricUiTheme.ApplyToForm(dlg, EccentricUiTheme.Current); })); } catch { }
                        return;
                    }
                    EccentricUiTheme.ApplyToForm(dlg, EccentricUiTheme.Current);
                };
                EccentricUiTheme.ThemeChanged += dlgTheme;
                dlg.FormClosed += delegate { EccentricUiTheme.ThemeChanged -= dlgTheme; };

                if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                startMs = (int)nStart.Value;
                endMs = (int)nEnd.Value;
                return endMs > startMs;
            }
        }

        void ConvertMp4Dialog()
        {
            using (OpenFileDialog ofd = new OpenFileDialog())
            {
                ofd.Filter = "MP4 Video (*.mp4)|*.mp4";
                if (ofd.ShowDialog(this) != DialogResult.OK) return;
                string outGif = PathSafety.UniquePath(Path.GetDirectoryName(ofd.FileName), Path.GetFileNameWithoutExtension(ofd.FileName), ".gif");
                string packDir = Path.Combine(EccentricSettings.Current.ProfileRoot, "packs", "media-mp4");
                ArtifactReceipt receipt;
                RecordingMetrics metrics;
                string code, err;
                if (RecordingEngine.TryConvertMp4ToGif(ofd.FileName, packDir, outGif, 10, 800, 30, false, out receipt, out metrics, out code, out err))
                {
                    UpdateLastSavedPath(receipt.Path);
                    SetStatusBadge("SAVED", BadgeTone.Success, false);
                    lblIndicator.ForeColor = EccentricUiTheme.Current.Blush;
                    lblIndicator.Text = "Converted GIF: " + Path.GetFileName(receipt.Path);
                }
                else
                {
                    MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        int S(int px)
        {
            return DpiLayout.S(px, scale);
        }

        void ClearFrames()
        {
            for (int i = 0; i < frames.Count; i++) if (frames[i] != null) frames[i].Dispose();
            frames.Clear();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            EccentricUiTheme.ThemeChanged -= onThemeChanged;
            frameTimer.Stop();
            frameTimer.Dispose();
            ClearFrames();
            base.OnFormClosed(e);
        }
    }
}
