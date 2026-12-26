using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Eccentric.Ui
{
    /// <summary>
    /// Side-by-side Offline OCR, Table, Formula, QR/Barcode, and Sensitive Redaction Review workspace
    /// (OCR-01..OCR-12, PIN-09). Includes selectable text word-box overlay mapped accurately to zoom/DPI.
    /// All OCR/QR content is strictly treated as untrusted text data (never executed or opened).
    /// </summary>
    internal sealed class OcrReviewForm : Form
    {
        readonly float scale;
        readonly string imagePath;
        readonly Bitmap sourceBitmap;
        readonly string ocrPackDir;
        readonly string barcodePackDir;
        readonly Action<IList<RedactionCandidateBox>> onApplyRedactionBoxes;

        readonly OcrImageCanvas imageCanvas = new OcrImageCanvas();
        readonly ThemedTabStrip tabs;
        readonly Panel bannerHost = new Panel();
        readonly EmptyStateBanner ocrEmptyBanner;
        readonly TextBox txtResult = new TextBox();
        readonly CheckBox chkUnwrapPdf = new CheckBox();
        readonly DataGridView dgvTable = new DataGridView();
        readonly CheckedListBox clbSensitive = new CheckedListBox();
        readonly TextBox txtFormula = new TextBox();
        readonly ListBox lstBarcodes = new ListBox();
        readonly Label lblStatus = new Label();

        EventHandler onThemeChanged;
        OcrTextResult lastOcr;
        OcrTableGrid lastTable;
        List<RedactionCandidateBox> lastCandidates = new List<RedactionCandidateBox>();
        readonly HashSet<int> selectedWordIndices = new HashSet<int>();

        public OcrReviewForm(
            string imagePath,
            string ocrPackDir,
            string barcodePackDir,
            Action<IList<RedactionCandidateBox>> applyRedactionsCallback)
        {
            AutoScaleMode = AutoScaleMode.None;
            scale = DpiLayout.ScaleForForm(this);

            this.imagePath = imagePath;
            this.ocrPackDir = ocrPackDir;
            this.barcodePackDir = barcodePackDir;
            this.onApplyRedactionBoxes = applyRedactionsCallback;

            Bitmap loaded;
            ImageHeaderInfo hdr;
            string code, err;
            if (!string.IsNullOrEmpty(imagePath) && ImageFileCodec.TryLoadBitmapBounded(imagePath, out loaded, out hdr, out code, out err))
                sourceBitmap = loaded;

            Text = "DisplayShot Eccentric - Offline Recognition Review";
            Font = DpiLayout.UiFont(scale, 12f, false);
            ClientSize = DpiLayout.Sz(1080, 660, scale);
            MinimumSize = DpiLayout.Sz(860, 540, scale);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;

            tabs = new ThemedTabStrip(scale);
            ocrEmptyBanner = new EmptyStateBanner(
                "Offline OCR pack not provisioned",
                "Provision a verified local OCR pack via tools/pack_tool.py (manifest: pack.manifest.json) under your Eccentric packs directory. Zero cloud OCR fallback is used.",
                scale);

            BuildUi();
            EccentricUiTheme.ApplyToForm(this, EccentricUiTheme.Current);

            onThemeChanged = delegate { EccentricUiTheme.ApplyToForm(this, EccentricUiTheme.Current); };
            EccentricUiTheme.ThemeChanged += onThemeChanged;

            RunOfflineRecognition();
        }

        int S(int px)
        {
            return DpiLayout.S(px, scale);
        }

        void BuildUi()
        {
            SplitContainer split = new SplitContainer();
            split.Size = ClientSize;
            split.Dock = DockStyle.Fill;
            split.Panel1MinSize = S(260);
            split.Panel2MinSize = S(520);
            split.SplitterDistance = S(460);

            imageCanvas.Dock = DockStyle.Fill;
            imageCanvas.Paint += PaintOverlayBoxes;
            imageCanvas.MouseClick += OnCanvasClick;
            split.Panel1.Controls.Add(imageCanvas);

            bannerHost.Dock = DockStyle.Top;
            bannerHost.Height = S(84);
            bannerHost.Padding = new Padding(S(10), S(8), S(10), S(4));
            bannerHost.Visible = IsOcrPackMissing();
            ocrEmptyBanner.Dock = DockStyle.Fill;
            bannerHost.Controls.Add(ocrEmptyBanner);

            tabs.Dock = DockStyle.Fill;

            // Tab 1: Text (OCR-01..05, OCR-10)
            Panel tpText = tabs.AddPage("Text");
            chkUnwrapPdf.Text = "Unwrap PDF line breaks (preserve paragraphs)";
            chkUnwrapPdf.Dock = DockStyle.Top;
            chkUnwrapPdf.Height = S(28);
            chkUnwrapPdf.CheckedChanged += delegate { RefreshTextDisplay(); };

            Panel txtBtns = new Panel();
            txtBtns.Dock = DockStyle.Bottom;
            txtBtns.Height = S(42);
            ThemedButton btnCopyAll = MakeBtn("Copy All Text", ButtonVariant.Primary, 0, S(8), S(146), S(30), "action-copy", "Copy full extracted text to clipboard");
            btnCopyAll.Click += delegate { CopyTextSafely(txtResult.Text); };
            ThemedButton btnCopySel = MakeBtn("Copy Selected Overlay Words", ButtonVariant.Secondary, S(154), S(8), S(216), S(30), null, "Copy only word boxes clicked in the image preview");
            btnCopySel.Click += delegate { CopySelectedOverlayWords(); };
            txtBtns.Controls.AddRange(new Control[] { btnCopyAll, btnCopySel });

            txtResult.Dock = DockStyle.Fill;
            txtResult.Multiline = true;
            txtResult.ScrollBars = ScrollBars.Both;
            txtResult.BorderStyle = BorderStyle.FixedSingle;
            tpText.Controls.Add(txtResult);
            tpText.Controls.Add(chkUnwrapPdf);
            tpText.Controls.Add(txtBtns);

            // Tab 2: Table (OCR-06, OCR-07, OCR-08)
            Panel tpTable = tabs.AddPage("Table");
            dgvTable.Dock = DockStyle.Fill;
            dgvTable.AllowUserToAddRows = false;
            dgvTable.ColumnHeadersHeight = S(28);
            dgvTable.RowTemplate.Height = S(26);
            Panel tblBtns = new Panel();
            tblBtns.Dock = DockStyle.Bottom;
            tblBtns.Height = S(42);
            ThemedButton btnMd = MakeBtn("Copy Markdown", ButtonVariant.Secondary, 0, S(8), S(134), S(30), null, "Copy table formatted as Markdown");
            btnMd.Click += delegate { CopyTextSafely(OcrEngine.ExportMarkdownTable(ReadEditedGrid())); };
            ThemedButton btnSafeTsv = MakeBtn("Copy Safe TSV", ButtonVariant.Primary, S(142), S(8), S(148), S(30), "action-copy", "Copy TSV with spreadsheet formula neutralization");
            btnSafeTsv.Click += delegate
            {
                int n;
                string tsv = OcrEngine.ExportTsvSafeSpreadsheet(ReadEditedGrid(), out n);
                CopyTextSafely(tsv);
                lblStatus.Text = "Copied safe spreadsheet TSV (" + n + " formula-prefixed cell(s) neutralized with leading ').";
            };
            ThemedButton btnRawTsv = MakeBtn("Copy Raw TSV...", ButtonVariant.Secondary, S(298), S(8), S(136), S(30), null, "Copy exact raw TSV without formula neutralization");
            btnRawTsv.Click += delegate
            {
                DialogResult dr = MessageBox.Show(this,
                    "Raw TSV copies exact cell text WITHOUT spreadsheet formula neutralization. Only paste into trusted tools. Continue?",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (dr == DialogResult.Yes) CopyTextSafely(OcrEngine.ExportTsvRaw(ReadEditedGrid()));
            };
            tblBtns.Controls.AddRange(new Control[] { btnMd, btnSafeTsv, btnRawTsv });
            tpTable.Controls.Add(dgvTable);
            tpTable.Controls.Add(tblBtns);

            // Tab 3: Sensitive Redaction Review (OCR-09)
            Panel tpRedact = tabs.AddPage("Sensitive");
            Label lblWarn = new Label();
            lblWarn.Dock = DockStyle.Top;
            lblWarn.Height = S(38);
            lblWarn.Tag = "warning";
            lblWarn.Text = "Candidate boxes only (no secret values logged). False negatives are possible — review image carefully.";
            clbSensitive.Dock = DockStyle.Fill;
            clbSensitive.CheckOnClick = true;
            clbSensitive.IntegralHeight = false;
            clbSensitive.BorderStyle = BorderStyle.FixedSingle;
            ThemedButton btnApplyRedact = MakeBtn("Apply Selected Redactions", ButtonVariant.Danger, 0, S(8), S(236), S(30), "tool-redact", "Apply irreversible opaque redaction to checked candidate boxes");
            btnApplyRedact.Click += delegate { ApplyCheckedRedactions(); };
            Panel redPanel = new Panel();
            redPanel.Dock = DockStyle.Bottom;
            redPanel.Height = S(42);
            redPanel.Controls.Add(btnApplyRedact);
            tpRedact.Controls.Add(clbSensitive);
            tpRedact.Controls.Add(lblWarn);
            tpRedact.Controls.Add(redPanel);

            // Tab 4: Formula (OCR-11)
            Panel tpFormula = tabs.AddPage("Formula");
            txtFormula.Dock = DockStyle.Fill;
            txtFormula.Multiline = true;
            txtFormula.ScrollBars = ScrollBars.Both;
            txtFormula.BorderStyle = BorderStyle.FixedSingle;
            txtFormula.Font = DpiLayout.MonoFont(scale, 12f);
            ThemedButton btnCopyTex = MakeBtn("Copy LaTeX", ButtonVariant.Primary, 0, S(8), S(136), S(30), "action-copy", "Copy extracted LaTeX formula");
            btnCopyTex.Click += delegate { CopyTextSafely(txtFormula.Text); };
            Panel fPanel = new Panel();
            fPanel.Dock = DockStyle.Bottom;
            fPanel.Height = S(42);
            fPanel.Controls.Add(btnCopyTex);
            tpFormula.Controls.Add(txtFormula);
            tpFormula.Controls.Add(fPanel);

            // Tab 5: QR / Barcode (OCR-12)
            Panel tpBar = tabs.AddPage("Barcodes");
            Label lblBarWarn = new Label();
            lblBarWarn.Dock = DockStyle.Top;
            lblBarWarn.Height = S(32);
            lblBarWarn.Tag = "warning";
            lblBarWarn.Text = "Decoded payloads are untrusted data. Auto-open / URL launch is strictly disabled.";
            lstBarcodes.Dock = DockStyle.Fill;
            lstBarcodes.IntegralHeight = false;
            lstBarcodes.BorderStyle = BorderStyle.FixedSingle;
            ThemedButton btnCopyBar = MakeBtn("Copy Selected Payload", ButtonVariant.Primary, 0, S(8), S(200), S(30), "action-copy", "Copy selected decoded QR/barcode payload as plain text");
            btnCopyBar.Click += delegate
            {
                if (lstBarcodes.SelectedItem != null) CopyTextSafely(lstBarcodes.SelectedItem.ToString());
            };
            Panel bPanel = new Panel();
            bPanel.Dock = DockStyle.Bottom;
            bPanel.Height = S(42);
            bPanel.Controls.Add(btnCopyBar);
            tpBar.Controls.Add(lstBarcodes);
            tpBar.Controls.Add(lblBarWarn);
            tpBar.Controls.Add(bPanel);

            // Tab 6: Offline Translate (P3-05)
            Panel tpTrans = tabs.AddPage("Translate");
            Label lblTrWarn = new Label();
            lblTrWarn.Dock = DockStyle.Top;
            lblTrWarn.Height = S(32);
            lblTrWarn.Tag = "warning";
            lblTrWarn.Text = "Strictly offline vetted pack translation only (zero cloud fallback). Review manually.";
            TextBox txtTrans = new TextBox();
            txtTrans.Dock = DockStyle.Fill;
            txtTrans.Multiline = true;
            txtTrans.ScrollBars = ScrollBars.Both;
            txtTrans.BorderStyle = BorderStyle.FixedSingle;
            Panel trPanel = new Panel();
            trPanel.Dock = DockStyle.Bottom;
            trPanel.Height = S(42);
            ComboBox cmbTo = new ComboBox();
            cmbTo.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbTo.Items.AddRange(new[] { "en", "es", "fr", "de", "pt", "ja", "zh" });
            cmbTo.SelectedIndex = 0;
            cmbTo.SetBounds(0, S(10), S(76), S(24));
            ThemedButton btnRunTr = MakeBtn("Translate Offline", ButtonVariant.Primary, S(84), S(8), S(156), S(30), null, "Translate extracted text using local vetted offline pack");
            btnRunTr.Click += delegate
            {
                string trPack = Path.Combine(Path.Combine(EccentricSettings.Current.ProfileRoot, "packs"), "translate");
                string outTxt, eng, c, e;
                List<string> w;
                if (OcrEngine.TryTranslateOffline(txtResult.Text, trPack, "auto", cmbTo.SelectedItem.ToString(), 15000, out outTxt, out eng, out w, out c, out e))
                {
                    txtTrans.Text = outTxt;
                    lblStatus.Text = "Translated offline via " + eng + " (review required).";
                }
                else
                {
                    txtTrans.Text = "Offline translation unavailable (" + c + "): " + e;
                }
            };
            ThemedButton btnCopyTr = MakeBtn("Copy Translation", ButtonVariant.Secondary, S(248), S(8), S(162), S(30), "action-copy", "Copy offline translation output");
            btnCopyTr.Click += delegate { CopyTextSafely(txtTrans.Text); };
            trPanel.Controls.AddRange(new Control[] { cmbTo, btnRunTr, btnCopyTr });
            tpTrans.Controls.Add(txtTrans);
            tpTrans.Controls.Add(lblTrWarn);
            tpTrans.Controls.Add(trPanel);

            split.Panel2.Controls.Add(tabs);
            split.Panel2.Controls.Add(bannerHost);

            Panel statusBar = new Panel();
            statusBar.Dock = DockStyle.Bottom;
            statusBar.Height = S(30);
            statusBar.Tag = "surface";
            statusBar.Paint += delegate(object sender, PaintEventArgs pe)
            {
                using (Pen div = new Pen(EccentricUiTheme.Current.Slate))
                    pe.Graphics.DrawLine(div, 0, 0, statusBar.Width, 0);
            };

            lblStatus.Dock = DockStyle.Fill;
            lblStatus.Tag = "muted";
            lblStatus.BackColor = Color.Transparent;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            lblStatus.Padding = new Padding(S(10), 0, S(10), 0);
            statusBar.Controls.Add(lblStatus);

            Controls.Add(split);
            Controls.Add(statusBar);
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

        bool IsOcrPackMissing()
        {
            if (string.IsNullOrEmpty(ocrPackDir) || !Directory.Exists(ocrPackDir)) return true;
            return !File.Exists(Path.Combine(ocrPackDir, "pack.manifest.json"));
        }

        void RunOfflineRecognition()
        {
            if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath))
            {
                lblStatus.Text = "No source image provided.";
                bannerHost.Visible = IsOcrPackMissing();
                return;
            }

            string code, err;
            if (OcrEngine.TryExtractText(imagePath, ocrPackDir, "eng", OfflineProviderPack.DefaultTimeoutMs, out lastOcr, out code, out err))
            {
                bannerHost.Visible = false;
                RefreshTextDisplay();
                lastTable = OcrEngine.InferTable(lastOcr.Words);
                PopulateTableGrid(lastTable);
                List<string> redWarns;
                lastCandidates = OcrEngine.ProposeSensitiveBoxes(lastOcr.Words, out redWarns);
                clbSensitive.Items.Clear();
                for (int i = 0; i < lastCandidates.Count; i++)
                {
                    RedactionCandidateBox c = lastCandidates[i];
                    clbSensitive.Items.Add(c.Category + " @ (" + c.Bounds.X + "," + c.Bounds.Y + " " + c.Bounds.Width + "x" + c.Bounds.Height + ")", true);
                }

                FormulaOcrResult fRes;
                if (OcrEngine.TryExtractFormula(imagePath, ocrPackDir, null, OfflineProviderPack.DefaultTimeoutMs, out fRes, out code, out err))
                    txtFormula.Text = fRes.Abstained ? ("[ABSTAINED] " + fRes.AbstainReason) : fRes.Latex;

                lblStatus.Text = "Offline OCR complete: " + lastOcr.Words.Count + " words, mean confidence " + lastOcr.MeanConfidence.ToString("0.0") + "%.";
            }
            else
            {
                ocrEmptyBanner.Title = "Offline OCR pack unavailable (" + code + ")";
                ocrEmptyBanner.Detail = "Provision a verified local OCR pack using tools/pack_tool.py (manifest: pack.manifest.json). " + err;
                bannerHost.Visible = true;
                txtResult.Text = "Offline OCR unavailable (" + code + "): " + err;
                lblStatus.Text = "OCR pack not provisioned or failed (" + code + ").";
            }

            List<BarcodeSymbol> syms;
            if (OcrEngine.TryDecodeBarcodes(imagePath, barcodePackDir, OfflineProviderPack.DefaultTimeoutMs, out syms, out code, out err))
            {
                lstBarcodes.Items.Clear();
                for (int i = 0; i < syms.Count; i++)
                    lstBarcodes.Items.Add("[" + syms[i].Symbology + "] " + syms[i].Payload);
            }

            imageCanvas.Invalidate();
        }

        void RefreshTextDisplay()
        {
            if (lastOcr == null) return;
            txtResult.Text = (chkUnwrapPdf.Checked ? lastOcr.UnwrappedPdfText : lastOcr.LayoutText).Replace("\n", "\r\n");
        }

        void PopulateTableGrid(OcrTableGrid g)
        {
            dgvTable.Columns.Clear();
            dgvTable.Rows.Clear();
            if (g == null || g.ColumnCount == 0) return;
            for (int c = 0; c < g.ColumnCount; c++)
                dgvTable.Columns.Add("col" + c, "Col " + (c + 1));
            for (int r = 0; r < g.Rows.Count; r++)
            {
                object[] vals = new object[g.ColumnCount];
                for (int c = 0; c < g.ColumnCount; c++)
                    vals[c] = c < g.Rows[r].Count ? g.Rows[r][c] : "";
                dgvTable.Rows.Add(vals);
            }
        }

        OcrTableGrid ReadEditedGrid()
        {
            OcrTableGrid g = new OcrTableGrid();
            g.ColumnCount = dgvTable.Columns.Count;
            g.RowCount = dgvTable.Rows.Count;
            for (int r = 0; r < dgvTable.Rows.Count; r++)
            {
                List<string> row = new List<string>();
                for (int c = 0; c < dgvTable.Columns.Count; c++)
                {
                    object v = dgvTable.Rows[r].Cells[c].Value;
                    row.Add(v == null ? "" : v.ToString());
                }
                g.Rows.Add(row);
            }
            return g;
        }

        RectangleF ImageDrawRect()
        {
            if (sourceBitmap == null || imageCanvas.Width <= 0 || imageCanvas.Height <= 0) return RectangleF.Empty;
            int pad = S(10);
            int availW = Math.Max(1, imageCanvas.Width - pad * 2);
            int availH = Math.Max(1, imageCanvas.Height - pad * 2);
            float ratio = Math.Min((float)availW / sourceBitmap.Width, (float)availH / sourceBitmap.Height);
            float w = sourceBitmap.Width * ratio, h = sourceBitmap.Height * ratio;
            return new RectangleF((imageCanvas.Width - w) / 2f, (imageCanvas.Height - h) / 2f, w, h);
        }

        void PaintOverlayBoxes(object sender, PaintEventArgs e)
        {
            EccentricPalette pal = EccentricUiTheme.Current;
            e.Graphics.Clear(pal.Surface);

            if (sourceBitmap == null)
            {
                TextRenderer.DrawText(
                    e.Graphics,
                    "No source image loaded",
                    DpiLayout.UiFont(scale, 12.5f, false),
                    imageCanvas.ClientRectangle,
                    pal.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                return;
            }

            RectangleF dst = ImageDrawRect();
            e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            e.Graphics.DrawImage(sourceBitmap, dst);
            using (Pen borderPen = new Pen(pal.Slate, 1f))
                e.Graphics.DrawRectangle(borderPen, dst.X, dst.Y, dst.Width, dst.Height);

            float sx = dst.Width / sourceBitmap.Width;
            float sy = dst.Height / sourceBitmap.Height;

            if (lastOcr != null)
            {
                using (Pen wordPen = new Pen(pal.Grape, 1.25f))
                using (Pen selOuterPen = new Pen(pal.FocusRing, 2.5f))
                using (Pen selInnerPen = new Pen(pal.Blush, 1.4f))
                {
                    for (int i = 0; i < lastOcr.Words.Count; i++)
                    {
                        IntRect b = lastOcr.Words[i].Bounds;
                        RectangleF r = new RectangleF(dst.X + b.X * sx, dst.Y + b.Y * sy, b.Width * sx, b.Height * sy);
                        if (selectedWordIndices.Contains(i))
                        {
                            e.Graphics.DrawRectangle(selOuterPen, r.X, r.Y, r.Width, r.Height);
                            e.Graphics.DrawRectangle(selInnerPen, r.X, r.Y, r.Width, r.Height);
                        }
                        else
                        {
                            e.Graphics.DrawRectangle(wordPen, r.X, r.Y, r.Width, r.Height);
                        }
                    }
                }
            }
        }

        void OnCanvasClick(object sender, MouseEventArgs e)
        {
            if (sourceBitmap == null || lastOcr == null) return;
            RectangleF dst = ImageDrawRect();
            if (!dst.Contains(e.Location)) return;
            int ix = (int)((e.X - dst.X) * sourceBitmap.Width / dst.Width);
            int iy = (int)((e.Y - dst.Y) * sourceBitmap.Height / dst.Height);
            for (int i = 0; i < lastOcr.Words.Count; i++)
            {
                if (lastOcr.Words[i].Bounds.Contains(ix, iy))
                {
                    if (selectedWordIndices.Contains(i)) selectedWordIndices.Remove(i);
                    else selectedWordIndices.Add(i);
                    imageCanvas.Invalidate();
                    return;
                }
            }
        }

        void CopySelectedOverlayWords()
        {
            if (lastOcr == null || selectedWordIndices.Count == 0) return;
            List<int> idxs = new List<int>(selectedWordIndices);
            idxs.Sort();
            List<string> words = new List<string>();
            for (int i = 0; i < idxs.Count; i++) words.Add(lastOcr.Words[idxs[i]].Text);
            CopyTextSafely(string.Join(" ", words.ToArray()));
        }

        void CopyTextSafely(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
                lblStatus.Text = "Copied text to clipboard.";
            }
            catch (Exception ex)
            {
                lblStatus.Text = "Clipboard busy (prior clipboard preserved): " + ex.Message;
            }
        }

        void ApplyCheckedRedactions()
        {
            if (onApplyRedactionBoxes == null) return;
            List<RedactionCandidateBox> chosen = new List<RedactionCandidateBox>();
            for (int i = 0; i < clbSensitive.Items.Count && i < lastCandidates.Count; i++)
                if (clbSensitive.GetItemChecked(i)) chosen.Add(lastCandidates[i]);
            onApplyRedactionBoxes(chosen);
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
                if (focused is IDataGridViewEditingControl)
                    return base.ProcessCmdKey(ref msg, keyData);
                DataGridView activeGrid = focused as DataGridView;
                if (activeGrid != null && activeGrid.IsCurrentCellInEditMode)
                    return base.ProcessCmdKey(ref msg, keyData);
                Close();
                return true;
            }
            if (tabs != null && tabs.TabCount > 1)
            {
                if (keyData == (Keys.Control | Keys.Tab))
                {
                    tabs.SelectedIndex = (tabs.SelectedIndex + 1) % tabs.TabCount;
                    return true;
                }
                if (keyData == (Keys.Control | Keys.Shift | Keys.Tab))
                {
                    tabs.SelectedIndex = (tabs.SelectedIndex - 1 + tabs.TabCount) % tabs.TabCount;
                    return true;
                }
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
            if (sourceBitmap != null) sourceBitmap.Dispose();
            base.OnFormClosed(e);
        }

        sealed class OcrImageCanvas : Control, IThemedControl
        {
            public OcrImageCanvas()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                BackColor = EccentricUiTheme.Current.Surface;
            }

            public void ApplyPalette(EccentricPalette p)
            {
                EccentricPalette pal = p ?? EccentricUiTheme.Current;
                BackColor = pal.Surface;
                Invalidate();
            }
        }
    }
}
