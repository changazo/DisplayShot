using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    /// <summary>
    /// Dedicated Beautify and Compose workspace (EXP-01..EXP-11) backed by BeautifyComposeEngine.
    /// Raw PNG default remains unchanged for ordinary captures; this workspace applies explicit
    /// rounded corners, transparent/solid/gradient backgrounds, drop shadows, padding, watermarks,
    /// aspect ratio presets, horizontal/vertical/grid collage, and export scaling.
    /// </summary>
    internal sealed class BeautifyComposeForm : Form
    {
        readonly float scale;
        readonly List<string> imagePaths = new List<string>();
        readonly ListBox listInputs = new ListBox();
        readonly CheckerboardPreviewBox previewBox;
        readonly Label lblReadout = new Label();
        readonly Label lblWarnings = new Label();
        readonly Timer previewDebounce = new Timer();

        readonly ComboBox cmbLayout = new ComboBox();
        readonly NumericUpDown numColumns = new NumericUpDown();
        readonly NumericUpDown numGap = new NumericUpDown();
        readonly ComboBox cmbAlign = new ComboBox();
        readonly NumericUpDown numRounded = new NumericUpDown();
        readonly NumericUpDown numPadding = new NumericUpDown();
        readonly CheckBox chkShadow = new CheckBox();
        readonly NumericUpDown numShadowBlur = new NumericUpDown();
        readonly ComboBox cmbBackground = new ComboBox();
        readonly ComboBox cmbAspect = new ComboBox();
        readonly ComboBox cmbWatermarkMode = new ComboBox();
        readonly TextBox txtWatermark = new TextBox();
        readonly ComboBox cmbScale = new ComboBox();
        readonly ComboBox cmbFormat = new ComboBox();
        readonly NumericUpDown numQuality = new NumericUpDown();
        readonly CheckBox chkLabels = new CheckBox();

        ThemedButton btnUp;
        ThemedButton btnDown;
        ThemedButton btnRem;
        ThemedButton btnExport;
        ThemedButton btnCopy;

        sealed class CachedBitmapEntry
        {
            public Bitmap Image;
            public long FileLength;
            public DateTime LastWriteUtc;
        }

        readonly Dictionary<string, CachedBitmapEntry> inputCache = new Dictionary<string, CachedBitmapEntry>(StringComparer.OrdinalIgnoreCase);
        EventHandler onThemeChanged;
        bool suppressPreview = true;
        Bitmap currentPreview;

        public BeautifyComposeForm(IList<string> initialPaths)
        {
            AutoScaleMode = AutoScaleMode.None;
            scale = DpiLayout.ScaleForForm(this);

            Text = "DisplayShot Eccentric - Beautify & Compose";
            Font = DpiLayout.UiFont(scale, 12f, false);
            ClientSize = DpiLayout.Sz(1040, 720, scale);
            MinimumSize = DpiLayout.Sz(860, 580, scale);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            previewBox = new CheckerboardPreviewBox(scale);
            previewBox.EmptyTitle = "No images in composition";
            previewBox.EmptyHint = "Click Add... to load one or more screenshots and preview framing, rounded corners, drop shadows, transparency, and collage layouts.";

            previewDebounce.Interval = 120;
            previewDebounce.Tick += delegate
            {
                previewDebounce.Stop();
                UpdatePreview();
            };

            if (initialPaths != null)
            {
                for (int i = 0; i < initialPaths.Count; i++)
                {
                    if (!string.IsNullOrEmpty(initialPaths[i]) && File.Exists(initialPaths[i]))
                        imagePaths.Add(initialPaths[i]);
                }
            }

            BuildLayout();
            EccentricUiTheme.ApplyToForm(this, EccentricUiTheme.Current);

            onThemeChanged = delegate { EccentricUiTheme.ApplyToForm(this, EccentricUiTheme.Current); };
            EccentricUiTheme.ThemeChanged += onThemeChanged;

            RefreshList();
            suppressPreview = false;
            UpdatePreview();
        }

        int S(int px)
        {
            return DpiLayout.S(px, scale);
        }

        void BuildLayout()
        {
            Panel leftHost = new Panel();
            leftHost.Dock = DockStyle.Left;
            leftHost.Width = S(336);

            Panel leftScroll = new Panel();
            leftScroll.Dock = DockStyle.Fill;
            leftScroll.AutoScroll = true;
            leftScroll.AutoScrollMargin = new Size(0, S(12));

            int y = S(10);
            AddHeader(leftScroll, "Inputs (ordered)", ref y);

            listInputs.SetBounds(S(12), y, S(292), S(88));
            listInputs.IntegralHeight = false;
            listInputs.BorderStyle = BorderStyle.FixedSingle;
            listInputs.SelectedIndexChanged += delegate { UpdateActionButtonStates(); };
            leftScroll.Controls.Add(listInputs);
            y += S(94);

            ThemedButton btnAdd = MakeBtn("Add...", ButtonVariant.Secondary, S(12), y, S(72), S(28), null, "Add one or more local images");
            btnAdd.Click += delegate { AddInputFiles(); };
            btnUp = MakeBtn("Up", ButtonVariant.Secondary, S(90), y, S(54), S(28), null, "Move selected image earlier");
            btnUp.Click += delegate { MoveSelected(-1); };
            btnDown = MakeBtn("Down", ButtonVariant.Secondary, S(150), y, S(66), S(28), null, "Move selected image later");
            btnDown.Click += delegate { MoveSelected(1); };
            btnRem = MakeBtn("Remove", ButtonVariant.Danger, S(222), y, S(82), S(28), null, "Remove selected image from composition");
            btnRem.Click += delegate { RemoveSelected(); };
            leftScroll.Controls.AddRange(new Control[] { btnAdd, btnUp, btnDown, btnRem });
            y += S(38);

            AddHeader(leftScroll, "Layout & Framing", ref y);
            AddCombo(leftScroll, "Layout:", cmbLayout, new[] { "single", "horizontal", "vertical", "grid" }, 0, ref y);
            AddNum(leftScroll, "Grid columns:", numColumns, 1, 8, 2, ref y);
            AddNum(leftScroll, "Gap (px):", numGap, 0, 256, 16, ref y);
            AddCombo(leftScroll, "Alignment:", cmbAlign, new[] { "start", "center", "end" }, 1, ref y);
            AddCombo(leftScroll, "Aspect ratio:", cmbAspect, new[] { "auto", "original", "1:1", "4:3", "16:9", "3:2" }, 0, ref y);
            AddNum(leftScroll, "Padding (px):", numPadding, 0, 256, 32, ref y);
            AddNum(leftScroll, "Rounded (px):", numRounded, 0, 128, 12, ref y);

            chkLabels.Text = "Show filename labels";
            chkLabels.SetBounds(S(12), y, S(284), S(24));
            chkLabels.CheckedChanged += delegate { if (!suppressPreview) UpdatePreview(); };
            leftScroll.Controls.Add(chkLabels);
            y += S(30);

            AddHeader(leftScroll, "Background & Shadow", ref y);
            AddCombo(leftScroll, "Backdrop:", cmbBackground, new[]
            {
                "displayshot_grape", "midnight_slate", "lavender_mist", "sunset_blush",
                "clean_light", "clean_dark", "transparent", "solid:#2A313F"
            }, 0, ref y);

            chkShadow.Text = "Drop shadow (unclipped)";
            chkShadow.Checked = true;
            chkShadow.SetBounds(S(12), y, S(284), S(24));
            chkShadow.CheckedChanged += delegate { if (!suppressPreview) UpdatePreview(); };
            leftScroll.Controls.Add(chkShadow);
            y += S(28);
            AddNum(leftScroll, "Shadow blur:", numShadowBlur, 0, 64, 18, ref y);
            y += S(6);

            AddHeader(leftScroll, "Watermark & Export", ref y);
            AddCombo(leftScroll, "Watermark:", cmbWatermarkMode, new[] { "none", "text", "badge", "tiled" }, 0, ref y);

            Label lblWm = new Label();
            lblWm.Text = "Text:";
            lblWm.Tag = "muted";
            lblWm.TextAlign = ContentAlignment.MiddleLeft;
            lblWm.SetBounds(S(12), y, S(104), S(24));
            txtWatermark.SetBounds(S(120), y, S(184), S(24));
            txtWatermark.BorderStyle = BorderStyle.FixedSingle;
            txtWatermark.TextChanged += delegate { SchedulePreview(); };
            leftScroll.Controls.Add(lblWm);
            leftScroll.Controls.Add(txtWatermark);
            y += S(30);

            AddCombo(leftScroll, "Scale:", cmbScale, new[] { "1.0", "0.5", "0.75", "1.5", "2.0" }, 0, ref y);
            AddCombo(leftScroll, "Format:", cmbFormat, new[] { "png", "jpeg", "bmp", "gif", "tiff" }, 0, ref y);
            AddNum(leftScroll, "JPEG quality:", numQuality, 1, 100, 92, ref y);

            Panel leftActions = new Panel();
            leftActions.Dock = DockStyle.Bottom;
            leftActions.Height = S(54);
            leftActions.Tag = "surface";
            leftActions.Paint += delegate(object sender, PaintEventArgs pe)
            {
                using (Pen div = new Pen(EccentricUiTheme.Current.Slate))
                    pe.Graphics.DrawLine(div, 0, 0, leftActions.Width, 0);
            };

            btnExport = MakeBtn("Export...", ButtonVariant.Primary, S(12), S(11), S(152), S(32), "action-saveas", "Export composed image to file (Ctrl+S)");
            btnExport.Click += delegate { ExportFinal(); };
            btnCopy = MakeBtn("Copy Image", ButtonVariant.Secondary, S(172), S(11), S(152), S(32), "action-copy", "Copy composed image to clipboard");
            btnCopy.Click += delegate { CopyFinal(); };
            leftActions.Controls.Add(btnExport);
            leftActions.Controls.Add(btnCopy);

            leftHost.Controls.Add(leftScroll);
            leftHost.Controls.Add(leftActions);

            Panel right = new Panel();
            right.Dock = DockStyle.Fill;
            right.Padding = new Padding(S(12));
            right.Tag = "surface";

            lblReadout.Dock = DockStyle.Top;
            lblReadout.Height = S(28);
            lblReadout.Font = DpiLayout.UiFont(scale, 12f, true);
            lblReadout.Tag = "accent";
            lblReadout.TextAlign = ContentAlignment.MiddleLeft;
            lblReadout.Text = "Output: (no images loaded)";

            lblWarnings.Dock = DockStyle.Bottom;
            lblWarnings.Height = S(42);
            lblWarnings.Font = DpiLayout.UiFont(scale, 11.5f, false);
            lblWarnings.Tag = "warning";
            lblWarnings.TextAlign = ContentAlignment.MiddleLeft;

            previewBox.Dock = DockStyle.Fill;

            right.Controls.Add(previewBox);
            right.Controls.Add(lblReadout);
            right.Controls.Add(lblWarnings);

            Controls.Add(right);
            Controls.Add(leftHost);
        }

        void AddHeader(Panel p, string text, ref int y)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = DpiLayout.UiFont(scale, 12.5f, true);
            l.Tag = "accent";
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.SetBounds(S(12), y, S(292), S(22));
            p.Controls.Add(l);
            y += S(26);
        }

        void AddCombo(Panel p, string label, ComboBox c, string[] items, int selectedIdx, ref int y)
        {
            Label l = new Label();
            l.Text = label;
            l.Tag = "muted";
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.SetBounds(S(12), y, S(104), S(24));
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.Items.AddRange(items);
            c.SelectedIndex = selectedIdx;
            c.SetBounds(S(120), y, S(184), S(24));
            c.SelectedIndexChanged += delegate { if (!suppressPreview) UpdatePreview(); };
            p.Controls.Add(l);
            p.Controls.Add(c);
            y += S(30);
        }

        void AddNum(Panel p, string label, NumericUpDown n, int min, int max, int val, ref int y)
        {
            Label l = new Label();
            l.Text = label;
            l.Tag = "muted";
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.SetBounds(S(12), y, S(104), S(24));
            n.Minimum = min;
            n.Maximum = max;
            n.Value = val;
            n.BorderStyle = BorderStyle.FixedSingle;
            n.SetBounds(S(120), y, S(184), S(24));
            n.ValueChanged += delegate { SchedulePreview(); };
            p.Controls.Add(l);
            p.Controls.Add(n);
            y += S(30);
        }

        ThemedButton MakeBtn(string text, ButtonVariant variant, int x, int y, int w, int h, string glyphName, string hint)
        {
            ThemedButton b = new ThemedButton(text, variant);
            b.Font = DpiLayout.UiFont(scale, 12f, variant == ButtonVariant.Primary || variant == ButtonVariant.Danger);
            if (!string.IsNullOrEmpty(glyphName))
            {
                b.GlyphName = glyphName;
                b.GlyphSize = S(16);
            }
            if (!string.IsNullOrEmpty(hint))
                b.Hint = hint;
            b.SetBounds(x, y, w, h);
            return b;
        }

        void SchedulePreview()
        {
            if (suppressPreview) return;
            previewDebounce.Stop();
            previewDebounce.Start();
        }

        void UpdateActionButtonStates()
        {
            int idx = listInputs.SelectedIndex;
            bool hasSelection = idx >= 0 && idx < imagePaths.Count;
            if (btnUp != null) btnUp.Enabled = hasSelection && idx > 0;
            if (btnDown != null) btnDown.Enabled = hasSelection && idx < imagePaths.Count - 1;
            if (btnRem != null) btnRem.Enabled = hasSelection;
            if (btnExport != null) btnExport.Enabled = imagePaths.Count > 0;
            if (btnCopy != null) btnCopy.Enabled = imagePaths.Count > 0;
        }

        void RefreshList()
        {
            listInputs.Items.Clear();
            for (int i = 0; i < imagePaths.Count; i++)
                listInputs.Items.Add((i + 1) + ". " + Path.GetFileName(imagePaths[i]));
            if (imagePaths.Count > 1 && cmbLayout.SelectedIndex == 0)
                cmbLayout.SelectedIndex = 1; // default horizontal for multi-image
            UpdateActionButtonStates();
        }

        void AddInputFiles()
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Multiselect = true;
                dlg.Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    for (int i = 0; i < dlg.FileNames.Length; i++) imagePaths.Add(dlg.FileNames[i]);
                    RefreshList();
                    previewDebounce.Stop();
                    UpdatePreview();
                }
            }
        }

        void MoveSelected(int delta)
        {
            int idx = listInputs.SelectedIndex;
            if (idx < 0) return;
            int target = idx + delta;
            if (target < 0 || target >= imagePaths.Count) return;
            string item = imagePaths[idx];
            imagePaths.RemoveAt(idx);
            imagePaths.Insert(target, item);
            RefreshList();
            listInputs.SelectedIndex = target;
            previewDebounce.Stop();
            UpdatePreview();
        }

        void RemoveSelected()
        {
            int idx = listInputs.SelectedIndex;
            if (idx < 0) return;
            imagePaths.RemoveAt(idx);
            RefreshList();
            if (imagePaths.Count > 0)
                listInputs.SelectedIndex = Math.Min(idx, imagePaths.Count - 1);
            previewDebounce.Stop();
            UpdatePreview();
        }

        ComposeSpec BuildSpec()
        {
            ComposeSpec spec = new ComposeSpec();
            spec.Layout = cmbLayout.SelectedItem != null ? cmbLayout.SelectedItem.ToString() : "single";
            spec.Columns = (int)numColumns.Value;
            spec.GapPx = (int)numGap.Value;
            spec.Alignment = cmbAlign.SelectedItem != null ? cmbAlign.SelectedItem.ToString() : "center";
            spec.RoundedCornersPx = (int)numRounded.Value;
            int pad = (int)numPadding.Value;
            spec.PadTop = pad; spec.PadRight = pad; spec.PadBottom = pad; spec.PadLeft = pad;
            spec.Shadow = new ComposeShadowSpec();
            spec.Shadow.Enabled = chkShadow.Checked;
            spec.Shadow.BlurRadiusPx = (int)numShadowBlur.Value;
            spec.Shadow.OffsetX = 0;
            spec.Shadow.OffsetY = 8;
            spec.Shadow.ColorHex = "#000000";
            spec.Shadow.Opacity = 0.35;

            string bgSel = cmbBackground.SelectedItem != null ? cmbBackground.SelectedItem.ToString() : "displayshot_grape";
            if (bgSel == "transparent")
            {
                spec.Background = new ComposeBackgroundSpec();
                spec.Background.Kind = "transparent";
            }
            else if (bgSel.StartsWith("solid:", StringComparison.Ordinal))
            {
                spec.Background = new ComposeBackgroundSpec();
                spec.Background.Kind = "solid";
                spec.Background.ColorHex = bgSel.Substring(6);
            }
            else
            {
                ComposeBackgroundSpec preset;
                if (ComposeBackgroundSpec.TryFromPreset(bgSel, out preset))
                    spec.Background = preset;
            }

            spec.AspectRatio = cmbAspect.SelectedItem != null ? cmbAspect.SelectedItem.ToString() : "auto";
            spec.Watermark = new ComposeWatermarkSpec();
            spec.Watermark.Mode = cmbWatermarkMode.SelectedItem != null ? cmbWatermarkMode.SelectedItem.ToString() : "none";
            spec.Watermark.Text = txtWatermark.Text;
            spec.Watermark.Position = "bottom_right";
            spec.Watermark.FontSizePx = 18;
            spec.Watermark.ColorHex = "#EDE5FF";
            spec.Watermark.BackgroundHex = "#2A313F";
            spec.Watermark.Opacity = 0.55;
            spec.Watermark.AngleDeg = -30.0;

            double sc;
            if (!double.TryParse(cmbScale.SelectedItem != null ? cmbScale.SelectedItem.ToString() : "1.0",
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out sc))
                sc = 1.0;
            spec.Scale = sc;
            spec.OutputFormat = cmbFormat.SelectedItem != null ? cmbFormat.SelectedItem.ToString() : "png";
            spec.JpegQuality = (int)numQuality.Value;

            if (chkLabels.Checked)
            {
                spec.Labels = new List<string>();
                for (int i = 0; i < imagePaths.Count; i++)
                    spec.Labels.Add(Path.GetFileNameWithoutExtension(imagePaths[i]));
            }
            return spec;
        }

        List<Bitmap> LoadBitmaps(out string error)
        {
            error = null;
            List<Bitmap> list = new List<Bitmap>(imagePaths.Count);
            HashSet<string> active = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < imagePaths.Count; i++)
            {
                string path = imagePaths[i];
                active.Add(path);
                long fileLen = -1;
                DateTime mtime = DateTime.MinValue;
                try
                {
                    FileInfo fi = new FileInfo(path);
                    if (fi.Exists)
                    {
                        fileLen = fi.Length;
                        mtime = fi.LastWriteTimeUtc;
                    }
                }
                catch { }

                CachedBitmapEntry cached;
                if (inputCache.TryGetValue(path, out cached) && cached.Image != null
                    && cached.FileLength == fileLen && cached.LastWriteUtc == mtime)
                {
                    list.Add(cached.Image);
                    continue;
                }

                Bitmap bmp;
                ImageHeaderInfo hdr;
                string code, err;
                if (!ImageFileCodec.TryLoadBitmapBounded(path, out bmp, out hdr, out code, out err))
                {
                    error = err;
                    return null;
                }
                if (cached != null && cached.Image != null) cached.Image.Dispose();
                CachedBitmapEntry entry = new CachedBitmapEntry();
                entry.Image = bmp;
                entry.FileLength = fileLen;
                entry.LastWriteUtc = mtime;
                inputCache[path] = entry;
                list.Add(bmp);
            }

            // Evict any removed input paths from cache
            if (inputCache.Count > active.Count)
            {
                List<string> stale = new List<string>();
                foreach (string k in inputCache.Keys)
                    if (!active.Contains(k)) stale.Add(k);
                for (int i = 0; i < stale.Count; i++)
                {
                    CachedBitmapEntry old = inputCache[stale[i]];
                    if (old != null && old.Image != null) old.Image.Dispose();
                    inputCache.Remove(stale[i]);
                }
            }
            return list;
        }

        void ClearInputCache()
        {
            foreach (CachedBitmapEntry entry in inputCache.Values)
                if (entry != null && entry.Image != null) entry.Image.Dispose();
            inputCache.Clear();
        }

        void UpdatePreview()
        {
            if (imagePaths.Count == 0)
            {
                lblReadout.Text = "Output: (add one or more local images)";
                lblWarnings.Text = "";
                previewBox.Image = null;
                if (currentPreview != null) { currentPreview.Dispose(); currentPreview = null; }
                ClearInputCache();
                return;
            }
            string loadErr;
            List<Bitmap> bmps = LoadBitmaps(out loadErr);
            if (bmps == null)
            {
                lblReadout.Text = "Load error: " + loadErr;
                return;
            }
            ComposeSpec spec = BuildSpec();
            ComposeResult res;
            string code, err;
            if (!BeautifyComposeEngine.TryCompose(bmps, spec, out res, out code, out err))
            {
                lblReadout.Text = "Compose error (" + code + "): " + err;
                return;
            }
            using (res)
            {
                lblReadout.Text = "Output: " + res.OutputWidthPx + " x " + res.OutputHeightPx + " px (" + spec.OutputFormat.ToUpperInvariant() + ")";
                lblWarnings.Text = res.Warnings != null && res.Warnings.Count > 0 ? string.Join(" | ", res.Warnings.ToArray()) : "";
                Bitmap old = currentPreview;
                // Transfer ownership directly instead of cloning a full composed bitmap on every preview tick.
                currentPreview = res.Image;
                res.Image = null;
                previewBox.Image = currentPreview;
                if (old != null) old.Dispose();
            }
        }

        void ExportFinal()
        {
            if (imagePaths.Count == 0) return;
            previewDebounce.Stop();
            UpdatePreview();
            ComposeSpec spec = BuildSpec();
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Filter = "PNG (*.png)|*.png|JPEG (*.jpg)|*.jpg|BMP (*.bmp)|*.bmp|GIF (*.gif)|*.gif|TIFF (*.tif)|*.tif";
                dlg.DefaultExt = spec.OutputFormat == "jpeg" ? "jpg" : spec.OutputFormat;
                dlg.FileName = PathSafety.ExpandFilenameTemplate(EccentricSettings.Current.FilenameTemplate, DateTime.Now,
                    currentPreview != null ? currentPreview.Width : 0, currentPreview != null ? currentPreview.Height : 0, 1, "eccentric");
                if (dlg.ShowDialog(this) != DialogResult.OK) return;

                string loadErr;
                List<Bitmap> bmps = LoadBitmaps(out loadErr);
                if (bmps == null) { MessageBox.Show(this, loadErr, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); return; }
                ComposeResult res;
                string code, err;
                if (!BeautifyComposeEngine.TryCompose(bmps, spec, out res, out code, out err))
                {
                    MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                using (res)
                {
                    ArtifactReceipt receipt;
                    if (!ImageFileCodec.TrySaveBitmapAtomic(res.Image, dlg.FileName, spec.OutputFormat, spec.JpegQuality,
                        true, false, "user_export", null, false, null, SourceToOutputTransform.Identity(res.OutputWidthPx, res.OutputHeightPx),
                        out receipt, out code, out err))
                    {
                        MessageBox.Show(this, err, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    lblWarnings.Text = "Saved: " + receipt.Path + " (" + receipt.Bytes + " bytes)";
                }
            }
        }

        void CopyFinal()
        {
            if (imagePaths.Count == 0) return;
            previewDebounce.Stop();
            UpdatePreview();
            if (currentPreview == null) return;
            ClipboardWriteResult r = ClipboardService.WriteImage(currentPreview);
            lblWarnings.Text = r.Ok ? "Copied composed image to clipboard." : "Clipboard failed: " + r.Message;
        }

        static Control FindFocusedControl(Control root)
        {
            ContainerControl cc = root as ContainerControl;
            Control cur = cc != null ? cc.ActiveControl : null;
            while (cur is ContainerControl)
            {
                Control next = ((ContainerControl)cur).ActiveControl;
                if (next == null || next == cur) break;
                cur = next;
            }
            return cur;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Control focused = FindFocusedControl(this);
                ComboBox activeCombo = focused as ComboBox;
                if (activeCombo != null && activeCombo.DroppedDown)
                    return base.ProcessCmdKey(ref msg, keyData);
                Close();
                return true;
            }
            if (keyData == (Keys.Control | Keys.S))
            {
                ExportFinal();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (onThemeChanged != null)
            {
                EccentricUiTheme.ThemeChanged -= onThemeChanged;
                onThemeChanged = null;
            }
            previewDebounce.Stop();
            previewDebounce.Dispose();
            previewBox.Image = null;
            if (currentPreview != null) { currentPreview.Dispose(); currentPreview = null; }
            ClearInputCache();
            base.OnFormClosed(e);
        }
    }
}
