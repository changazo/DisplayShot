using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public sealed class OcrWordBox
    {
        public int BlockNum;
        public int ParNum;
        public int LineNum;
        public int WordNum;
        public IntRect Bounds;
        public double Confidence; // 0..100
        public string Text;

        public JsonValue ToJson()
        {
            JsonValue o = JsonValue.Object();
            o.Set("text", JsonValue.FromString(Text ?? ""));
            o.Set("confidence", JsonValue.FromDouble(Math.Round(Confidence, 2)));
            o.Set("x", JsonValue.FromInt(Bounds.X));
            o.Set("y", JsonValue.FromInt(Bounds.Y));
            o.Set("width", JsonValue.FromInt(Bounds.Width));
            o.Set("height", JsonValue.FromInt(Bounds.Height));
            o.Set("block", JsonValue.FromInt(BlockNum));
            o.Set("paragraph", JsonValue.FromInt(ParNum));
            o.Set("line", JsonValue.FromInt(LineNum));
            return o;
        }
    }

    public sealed class OcrTextResult
    {
        public string Engine;
        public string Language;
        public string LayoutText;
        public string PlainText;
        public string UnwrappedPdfText;
        public double MeanConfidence;
        public int LowConfidenceWordCount;
        public List<OcrWordBox> Words = new List<OcrWordBox>();
        public List<string> Warnings = new List<string>();
    }

    public sealed class OcrTableGrid
    {
        public List<List<string>> Rows = new List<List<string>>();
        public int RowCount;
        public int ColumnCount;
        public bool HasAmbiguousStructure;
        public List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Candidate redaction box ONLY (OCR-09): intentionally NEVER stores or logs raw detected secret strings!
    /// </summary>
    public sealed class RedactionCandidateBox
    {
        public IntRect Bounds;
        public string Category; // "email", "api_key_like", "card_like", "ssn_like", "secret_assignment"
        public double Confidence;

        public JsonValue ToJson()
        {
            JsonValue o = JsonValue.Object();
            o.Set("x", JsonValue.FromInt(Bounds.X));
            o.Set("y", JsonValue.FromInt(Bounds.Y));
            o.Set("width", JsonValue.FromInt(Bounds.Width));
            o.Set("height", JsonValue.FromInt(Bounds.Height));
            o.Set("category", JsonValue.FromString(Category ?? "sensitive"));
            o.Set("confidence", JsonValue.FromDouble(Math.Round(Confidence, 2)));
            return o;
        }
    }

    public sealed class FormulaOcrResult
    {
        public string SupportedDomain = "single-line algebraic/numeric ASCII equations (+, -, *, /, ^, _, =, (), simple variables)";
        public string Latex;
        public string RawText;
        public double Confidence;
        public bool Abstained;
        public string AbstainReason;
        public List<string> Warnings = new List<string>();
    }

    public sealed class BarcodeSymbol
    {
        public string Symbology;
        public string Payload;
        public bool HasBounds;
        public IntRect Bounds;

        public JsonValue ToJson()
        {
            JsonValue o = JsonValue.Object();
            o.Set("symbology", JsonValue.FromString(Symbology ?? "UNKNOWN"));
            o.Set("payload", JsonValue.FromString(Payload ?? ""));
            o.Set("untrustedData", JsonValue.FromBool(true));
            o.Set("autoActionDisabled", JsonValue.FromBool(true));
            if (HasBounds)
            {
                JsonValue b = JsonValue.Object();
                b.Set("x", JsonValue.FromInt(Bounds.X));
                b.Set("y", JsonValue.FromInt(Bounds.Y));
                b.Set("width", JsonValue.FromInt(Bounds.Width));
                b.Set("height", JsonValue.FromInt(Bounds.Height));
                o.Set("bounds", b);
            }
            return o;
        }
    }

    /// <summary>
    /// Offline OCR, table inference, Markdown/TSV export, sensitive-field candidate proposal,
    /// bounded algebraic formula-to-LaTeX with abstention, and safe QR/barcode decoding (OCR-01..OCR-12).
    /// All OCR/QR output is strictly untrusted data — never executed or navigated.
    /// </summary>
    public static class OcrEngine
    {
        static readonly Regex EmailRx = new Regex(@"^[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}$", RegexOptions.Compiled);
        static readonly Regex ApiKeyRx = new Regex(@"^(?:sk|pk|ghp|gho|ghu|AIza|AKIA)[A-Za-z0-9_\-]{8,}$", RegexOptions.Compiled);
        static readonly Regex SsnRx = new Regex(@"^\d{3}-\d{2}-\d{4}$", RegexOptions.Compiled);
        static readonly Regex CardRx = new Regex(@"^(?:\d{4}[\- ]?){3}\d{4}$", RegexOptions.Compiled);
        static readonly Regex SimpleFormulaRx = new Regex(@"^[A-Za-z0-9\s\+\-\*\/\^\=\(\)\[\]\._,<>]+$", RegexOptions.Compiled);

        public static bool TryExtractText(
            string imagePath,
            string packDir,
            string language,
            int timeoutMs,
            out OcrTextResult result,
            out string code,
            out string error)
        {
            return TryExtractText(imagePath, packDir, language, timeoutMs, 3, out result, out code, out error);
        }

        public static bool TryExtractText(
            string imagePath,
            string packDir,
            string language,
            int timeoutMs,
            int psm,
            out OcrTextResult result,
            out string code,
            out string error)
        {
            result = null;
            OfflinePackManifest pack;
            if (!OfflineProviderPack.TryLoadAndVerify(packDir, "ocr_text", out pack, out code, out error))
                return false;

            if (psm < 0 || psm > 13) psm = 3;
            string lang = string.IsNullOrEmpty(language) ? "eng" : SanitizeLang(language);
            StringBuilder args = new StringBuilder();
            args.Append(QuoteArg(imagePath)).Append(" stdout");
            if (!string.IsNullOrEmpty(pack.ResolvedDataDir))
                args.Append(" --tessdata-dir ").Append(QuoteArg(pack.ResolvedDataDir));
            args.Append(" -l ").Append(lang).Append(" --psm ").Append(psm).Append(" -c tessedit_create_tsv=1");

            WorkerExecResult exec = OfflineProviderPack.RunBoundedWorker(pack, args.ToString(), timeoutMs);
            if (!exec.Ok)
            {
                code = exec.Code;
                error = exec.Error;
                return false;
            }

            List<OcrWordBox> words = ParseTesseractTsv(exec.Stdout);
            result = BuildTextResult(pack.Engine, lang, words);
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static List<OcrWordBox> ParseTesseractTsv(string tsv)
        {
            List<OcrWordBox> words = new List<OcrWordBox>();
            if (string.IsNullOrEmpty(tsv)) return words;

            string[] lines = tsv.Replace("\r\n", "\n").Split('\n');
            for (int i = 1; i < lines.Length; i++) // skip header row
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line)) continue;
                string[] cols = line.Split('\t');
                if (cols.Length < 12) continue;
                int level;
                if (!int.TryParse(cols[0], out level) || level != 5) continue; // level 5 = word
                string text = cols[11] != null ? cols[11].Trim() : "";
                if (text.Length == 0) continue;

                OcrWordBox wb = new OcrWordBox();
                int.TryParse(cols[2], out wb.BlockNum);
                int.TryParse(cols[3], out wb.ParNum);
                int.TryParse(cols[4], out wb.LineNum);
                int.TryParse(cols[5], out wb.WordNum);
                int x, y, w, h;
                int.TryParse(cols[6], out x);
                int.TryParse(cols[7], out y);
                int.TryParse(cols[8], out w);
                int.TryParse(cols[9], out h);
                wb.Bounds = new IntRect(x, y, Math.Max(1, w), Math.Max(1, h));
                double conf;
                if (!double.TryParse(cols[10], NumberStyles.Float, CultureInfo.InvariantCulture, out conf)) conf = 0.0;
                wb.Confidence = Math.Max(0.0, Math.Min(100.0, conf));
                wb.Text = text;
                words.Add(wb);
            }
            return words;
        }

        public static OcrTextResult BuildTextResult(string engine, string lang, List<OcrWordBox> words)
        {
            OcrTextResult res = new OcrTextResult();
            res.Engine = engine ?? "tesseract";
            res.Language = lang ?? "eng";
            res.Words = words ?? new List<OcrWordBox>();

            StringBuilder layout = new StringBuilder();
            StringBuilder plain = new StringBuilder();
            int prevBlock = -1, prevPar = -1, prevLine = -1;
            double confSum = 0.0;
            int lowConf = 0;

            for (int i = 0; i < res.Words.Count; i++)
            {
                OcrWordBox w = res.Words[i];
                confSum += w.Confidence;
                if (w.Confidence < 60.0) lowConf++;

                bool newPar = prevBlock >= 0 && (w.BlockNum != prevBlock || w.ParNum != prevPar);
                bool newLine = prevLine >= 0 && !newPar && w.LineNum != prevLine;

                if (newPar)
                {
                    layout.Append("\n\n");
                    plain.Append("\n\n");
                }
                else if (newLine)
                {
                    layout.Append("\n");
                    plain.Append("\n");
                }
                else if (layout.Length > 0)
                {
                    layout.Append(" ");
                    plain.Append(" ");
                }

                layout.Append(w.Text);
                plain.Append(w.Text);
                prevBlock = w.BlockNum;
                prevPar = w.ParNum;
                prevLine = w.LineNum;
            }

            res.LayoutText = layout.ToString();
            res.PlainText = plain.ToString();
            res.UnwrappedPdfText = UnwrapPdfLineBreaks(res.LayoutText);
            res.MeanConfidence = res.Words.Count > 0 ? confSum / res.Words.Count : 0.0;
            res.LowConfidenceWordCount = lowConf;
            res.Warnings.Add("OCR output is untrusted extracted data and must be reviewed by the user.");
            if (lowConf > 0)
                res.Warnings.Add(lowConf + " word(s) had low OCR confidence (<60%).");
            return res;
        }

        /// <summary>
        /// Explicit PDF line-break unwrap (OCR-05): joins single line breaks inside paragraphs
        /// (re-joining hyphenated words) while strictly preserving blank-line paragraph boundaries.
        /// </summary>
        public static string UnwrapPdfLineBreaks(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string norm = text.Replace("\r\n", "\n");
            string[] paragraphs = norm.Split(new[] { "\n\n" }, StringSplitOptions.None);
            StringBuilder sb = new StringBuilder();
            for (int p = 0; p < paragraphs.Length; p++)
            {
                if (p > 0) sb.Append("\n\n");
                string[] lines = paragraphs[p].Split('\n');
                StringBuilder pBuf = new StringBuilder();
                for (int i = 0; i < lines.Length; i++)
                {
                    string ln = lines[i].Trim();
                    if (ln.Length == 0) continue;
                    if (pBuf.Length == 0)
                    {
                        pBuf.Append(ln);
                    }
                    else if (pBuf[pBuf.Length - 1] == '-' && pBuf.Length >= 2 && char.IsLetter(pBuf[pBuf.Length - 2]) && char.IsLetter(ln[0]))
                    {
                        pBuf.Length -= 1;
                        pBuf.Append(ln);
                    }
                    else
                    {
                        pBuf.Append(' ').Append(ln);
                    }
                }
                sb.Append(pBuf.ToString());
            }
            return sb.ToString();
        }

        /// <summary>
        /// Infers a structured table grid from OCR word bounding boxes (OCR-06), preserving blank cells
        /// and marking ambiguous / overlapping column structure without inventing values.
        /// </summary>
        public static OcrTableGrid InferTable(IList<OcrWordBox> words)
        {
            OcrTableGrid grid = new OcrTableGrid();
            if (words == null || words.Count == 0)
            {
                grid.Warnings.Add("No OCR words found to infer a table.");
                return grid;
            }

            // 1. Group words into horizontal rows by overlapping Y center
            List<OcrWordBox> sortedByY = new List<OcrWordBox>(words);
            sortedByY.Sort(delegate(OcrWordBox a, OcrWordBox b)
            {
                int cyA = a.Bounds.Y + a.Bounds.Height / 2;
                int cyB = b.Bounds.Y + b.Bounds.Height / 2;
                int c = cyA.CompareTo(cyB);
                return c != 0 ? c : a.Bounds.X.CompareTo(b.Bounds.X);
            });

            List<List<OcrWordBox>> rowGroups = new List<List<OcrWordBox>>();
            List<int> rowCenters = new List<int>();
            List<int> rowHeights = new List<int>();

            for (int i = 0; i < sortedByY.Count; i++)
            {
                OcrWordBox w = sortedByY[i];
                int cy = w.Bounds.Y + w.Bounds.Height / 2;
                int bestRow = -1;
                int bestDist = int.MaxValue;
                for (int r = 0; r < rowGroups.Count; r++)
                {
                    int tol = Math.Max(10, (rowHeights[r] + w.Bounds.Height) / 2);
                    int dist = Math.Abs(cy - rowCenters[r]);
                    if (dist <= tol && dist < bestDist)
                    {
                        bestDist = dist;
                        bestRow = r;
                    }
                }
                if (bestRow < 0)
                {
                    List<OcrWordBox> nr = new List<OcrWordBox>();
                    nr.Add(w);
                    rowGroups.Add(nr);
                    rowCenters.Add(cy);
                    rowHeights.Add(w.Bounds.Height);
                }
                else
                {
                    rowGroups[bestRow].Add(w);
                    rowCenters[bestRow] = (rowCenters[bestRow] + cy) / 2;
                    rowHeights[bestRow] = Math.Max(rowHeights[bestRow], w.Bounds.Height);
                }
            }

            // 2. Within each row, merge closely-spaced words into cell spans (gap > 1.8 * avg char width => new cell)
            List<List<OcrWordBox>> rowCells = new List<List<OcrWordBox>>();
            List<int> allCellLefts = new List<int>();
            for (int r = 0; r < rowGroups.Count; r++)
            {
                List<OcrWordBox> rw = rowGroups[r];
                rw.Sort(delegate(OcrWordBox a, OcrWordBox b) { return a.Bounds.X.CompareTo(b.Bounds.X); });
                List<OcrWordBox> cells = new List<OcrWordBox>();
                for (int i = 0; i < rw.Count; i++)
                {
                    OcrWordBox cur = rw[i];
                    if (cells.Count == 0)
                    {
                        cells.Add(CloneWord(cur));
                    }
                    else
                    {
                        OcrWordBox prev = cells[cells.Count - 1];
                        int gap = cur.Bounds.X - prev.Bounds.Right;
                        int charW = Math.Max(6, prev.Bounds.Height / 2);
                        if (gap <= charW * 2)
                        {
                            prev.Text = prev.Text + " " + cur.Text;
                            prev.Bounds = IntRect.Union(prev.Bounds, cur.Bounds);
                            prev.Confidence = Math.Min(prev.Confidence, cur.Confidence);
                        }
                        else
                        {
                            cells.Add(CloneWord(cur));
                        }
                    }
                }
                rowCells.Add(cells);
                for (int c = 0; c < cells.Count; c++) allCellLefts.Add(cells[c].Bounds.X);
            }

            // 3. Cluster column X anchors across all rows (preserves blank cells!)
            allCellLefts.Sort();
            List<int> colAnchors = new List<int>();
            int colClusterTol = 28;
            for (int i = 0; i < allCellLefts.Count; i++)
            {
                int x = allCellLefts[i];
                if (colAnchors.Count == 0 || x - colAnchors[colAnchors.Count - 1] > colClusterTol)
                    colAnchors.Add(x);
            }

            int numCols = Math.Max(1, colAnchors.Count);
            grid.ColumnCount = numCols;
            grid.RowCount = rowCells.Count;

            for (int r = 0; r < rowCells.Count; r++)
            {
                List<string> rowOut = new List<string>(numCols);
                for (int c = 0; c < numCols; c++) rowOut.Add("");
                List<OcrWordBox> cells = rowCells[r];
                for (int i = 0; i < cells.Count; i++)
                {
                    OcrWordBox cell = cells[i];
                    int bestCol = 0;
                    int bestDist = int.MaxValue;
                    for (int c = 0; c < numCols; c++)
                    {
                        int d = Math.Abs(cell.Bounds.X - colAnchors[c]);
                        if (d < bestDist) { bestDist = d; bestCol = c; }
                    }
                    if (rowOut[bestCol].Length > 0)
                    {
                        grid.HasAmbiguousStructure = true;
                        rowOut[bestCol] = rowOut[bestCol] + " " + cell.Text;
                    }
                    else
                    {
                        rowOut[bestCol] = cell.Text;
                    }
                }
                grid.Rows.Add(rowOut);
            }

            if (grid.HasAmbiguousStructure)
                grid.Warnings.Add("Ambiguous or merged column alignment detected; review inferred cells before export.");
            return grid;
        }

        /// <summary>Exports reviewed table grid as escaped GFM Markdown table (OCR-07).</summary>
        public static string ExportMarkdownTable(OcrTableGrid grid)
        {
            if (grid == null || grid.Rows.Count == 0 || grid.ColumnCount == 0) return "";
            StringBuilder sb = new StringBuilder();
            for (int r = 0; r < grid.Rows.Count; r++)
            {
                sb.Append('|');
                for (int c = 0; c < grid.ColumnCount; c++)
                {
                    string val = c < grid.Rows[r].Count ? (grid.Rows[r][c] ?? "") : "";
                    sb.Append(' ').Append(EscapeMarkdownCell(val)).Append(" |");
                }
                sb.Append('\n');
                if (r == 0)
                {
                    sb.Append('|');
                    for (int c = 0; c < grid.ColumnCount; c++) sb.Append(" --- |");
                    sb.Append('\n');
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Safe spreadsheet TSV export (OCR-08 default): neutralizes leading =, +, -, @, tab, CR
        /// formula characters with a leading apostrophe (') and documents the transformation.
        /// </summary>
        public static string ExportTsvSafeSpreadsheet(OcrTableGrid grid, out int neutralizedCells)
        {
            neutralizedCells = 0;
            if (grid == null || grid.Rows.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            for (int r = 0; r < grid.Rows.Count; r++)
            {
                for (int c = 0; c < grid.ColumnCount; c++)
                {
                    if (c > 0) sb.Append('\t');
                    string val = c < grid.Rows[r].Count ? (grid.Rows[r][c] ?? "") : "";
                    val = val.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
                    if (val.Length > 0 && IsSpreadsheetFormulaPrefix(val[0]))
                    {
                        val = "'" + val;
                        neutralizedCells++;
                    }
                    sb.Append(val);
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>Explicit raw TSV export (OCR-08 opt-in after review): exact cell values without formula prefixing.</summary>
        public static string ExportTsvRaw(OcrTableGrid grid)
        {
            if (grid == null || grid.Rows.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            for (int r = 0; r < grid.Rows.Count; r++)
            {
                for (int c = 0; c < grid.ColumnCount; c++)
                {
                    if (c > 0) sb.Append('\t');
                    string val = c < grid.Rows[r].Count ? (grid.Rows[r][c] ?? "") : "";
                    val = val.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");
                    sb.Append(val);
                }
                sb.Append('\n');
            }
            return sb.ToString();
        }

        /// <summary>
        /// Local sensitive-field candidate detector (OCR-09). Returns ONLY bounding boxes & categories —
        /// NEVER copies or logs raw matched secret text!
        /// </summary>
        public static List<RedactionCandidateBox> ProposeSensitiveBoxes(IList<OcrWordBox> words, out List<string> warnings)
        {
            warnings = new List<string>();
            warnings.Add("Automatic sensitive-field detection is heuristic and may have false negatives; human review is required before redaction.");
            List<RedactionCandidateBox> boxes = new List<RedactionCandidateBox>();
            if (words == null || words.Count == 0) return boxes;

            for (int i = 0; i < words.Count; i++)
            {
                OcrWordBox w = words[i];
                string t = w.Text != null ? w.Text.Trim().Trim(',', ';', '(', ')', '"', '\'') : "";
                if (t.Length == 0) continue;

                string cat = ClassifySensitiveToken(t);
                if (cat != null)
                {
                    RedactionCandidateBox b = new RedactionCandidateBox();
                    b.Bounds = InflateSafe(w.Bounds, 4);
                    b.Category = cat;
                    b.Confidence = Math.Round(Math.Max(0.5, w.Confidence / 100.0), 2);
                    boxes.Add(b);
                    continue;
                }

                // Multi-word credit-card sequence (e.g. "4111 1111 1111 1111")
                if (i + 3 < words.Count && IsFourDigits(t) && IsFourDigits(words[i + 1].Text)
                    && IsFourDigits(words[i + 2].Text) && IsFourDigits(words[i + 3].Text))
                {
                    IntRect u = IntRect.Union(IntRect.Union(w.Bounds, words[i + 1].Bounds),
                                              IntRect.Union(words[i + 2].Bounds, words[i + 3].Bounds));
                    RedactionCandidateBox b = new RedactionCandidateBox();
                    b.Bounds = InflateSafe(u, 4);
                    b.Category = "card_like";
                    b.Confidence = 0.85;
                    boxes.Add(b);
                    i += 3;
                    continue;
                }

                // Key/value label like "Password:" or "Token:" followed by next token on same line
                string lower = t.ToLowerInvariant();
                if ((lower == "password:" || lower == "secret:" || lower == "token:" || lower == "apikey:" || lower == "key:")
                    && i + 1 < words.Count && words[i + 1].LineNum == w.LineNum)
                {
                    RedactionCandidateBox b = new RedactionCandidateBox();
                    b.Bounds = InflateSafe(words[i + 1].Bounds, 4);
                    b.Category = "secret_assignment";
                    b.Confidence = 0.78;
                    boxes.Add(b);
                    i++;
                }
            }

            return boxes;
        }

        /// <summary>
        /// Bounded offline Math-to-LaTeX recognizer (OCR-11) with strict supported domain and abstention.
        /// Uses a vetted formula pack if provided; otherwise converts clean single-line algebraic equations
        /// from OCR output and ABSTAINS whenever outside the supported domain or low confidence.
        /// </summary>
        public static bool TryExtractFormula(
            string imagePath,
            string ocrPackDir,
            string formulaPackDir,
            int timeoutMs,
            out FormulaOcrResult result,
            out string code,
            out string error)
        {
            result = new FormulaOcrResult();
            code = ErrorCodes.OK;
            error = null;

            // Optional dedicated formula pack if user provisioned one
            if (!string.IsNullOrEmpty(formulaPackDir))
            {
                OfflinePackManifest fpack;
                if (OfflineProviderPack.TryLoadAndVerify(formulaPackDir, "ocr_formula", out fpack, out code, out error))
                {
                    WorkerExecResult exec = OfflineProviderPack.RunBoundedWorker(fpack, QuoteArg(imagePath), timeoutMs);
                    if (!exec.Ok) { code = exec.Code; error = exec.Error; return false; }
                    string outTex = (exec.Stdout ?? "").Trim();
                    if (outTex.Length == 0)
                    {
                        result.Abstained = true;
                        result.AbstainReason = "Formula pack returned empty result.";
                    }
                    else
                    {
                        result.Latex = outTex;
                        result.RawText = outTex;
                        result.Confidence = 0.85;
                    }
                    return true;
                }
            }

            OcrTextResult ocr;
            if (!TryExtractText(imagePath, ocrPackDir, "eng", timeoutMs, out ocr, out code, out error))
                return false;

            string raw = (ocr.PlainText ?? "").Trim();
            result.RawText = raw;
            result.Confidence = Math.Round(ocr.MeanConfidence / 100.0, 3);

            // Strict domain & abstention checks
            if (raw.Length == 0 || ocr.MeanConfidence < 55.0)
            {
                result.Abstained = true;
                result.AbstainReason = "Low confidence (" + ocr.MeanConfidence.ToString("0.0") + "%) or empty extraction; abstained rather than fabricating LaTeX.";
                result.Warnings.Add(result.AbstainReason);
                return true;
            }

            string[] lines = raw.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            List<string> converted = new List<string>();
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Trim();
                // Normalize common OCR unicode symbols into algebraic ASCII
                ln = ln.Replace("\u00B2", "^2").Replace("\u00B3", "^3").Replace("\u2212", "-").Replace("\u00D7", "*");
                if (ln.IndexOf('=') < 0 || !SimpleFormulaRx.IsMatch(ln))
                {
                    result.Abstained = true;
                    result.AbstainReason = "Line '" + ln + "' is outside the supported single-line algebraic subset; provision a dedicated offline formula pack or transcribe manually.";
                    result.Warnings.Add(result.AbstainReason);
                    return true;
                }
                converted.Add(ConvertSimpleAlgebraToLatex(ln));
            }

            result.Latex = string.Join(" \\\\ ", converted.ToArray());
            result.Abstained = false;
            result.Warnings.Add("Generated via bounded offline algebraic subset; verify LaTeX visually before use.");
            return true;
        }

        /// <summary>
        /// Offline QR / barcode decoder (OCR-12) using a vetted barcode pack (e.g. zbarimg or ZXing CLI).
        /// Strictly data-only output: never executes, navigates, or connects to decoded payloads!
        /// </summary>
        public static bool TryDecodeBarcodes(
            string imagePath,
            string barcodePackDir,
            int timeoutMs,
            out List<BarcodeSymbol> symbols,
            out string code,
            out string error)
        {
            symbols = new List<BarcodeSymbol>();
            OfflinePackManifest pack;
            if (!OfflineProviderPack.TryLoadAndVerify(barcodePackDir, "barcode", out pack, out code, out error))
                return false;

            string args = string.Equals(pack.Engine, "zbar", StringComparison.OrdinalIgnoreCase)
                ? "--quiet " + QuoteArg(imagePath)
                : QuoteArg(imagePath);

            WorkerExecResult exec = OfflineProviderPack.RunBoundedWorker(pack, args, timeoutMs);
            // Note: zbarimg returns exit code 4 when no barcodes are found in an image (not an error!)
            if (!exec.Ok && !(string.Equals(pack.Engine, "zbar", StringComparison.OrdinalIgnoreCase) && exec.ExitCode == 4))
            {
                code = exec.Code;
                error = exec.Error;
                return false;
            }

            string[] lines = (exec.Stdout ?? "").Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i].Trim();
                if (ln.Length == 0) continue;
                int colon = ln.IndexOf(':');
                BarcodeSymbol sym = new BarcodeSymbol();
                if (colon > 0)
                {
                    sym.Symbology = ln.Substring(0, colon).Trim();
                    sym.Payload = ln.Substring(colon + 1);
                }
                else
                {
                    sym.Symbology = "BARCODE";
                    sym.Payload = ln;
                }
                symbols.Add(sym);
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        /// <summary>
        /// Limited offline translation (P3-05) backed strictly by a SHA-256-verified local "translate" pack.
        /// Zero network, zero cloud fallback; output is explicitly flagged untrustedData + reviewRequired.
        /// </summary>
        public static bool TryTranslateOffline(
            string sourceText,
            string translatePackDir,
            string fromLang,
            string toLang,
            int timeoutMs,
            out string translatedText,
            out string engineName,
            out List<string> warnings,
            out string code,
            out string error)
        {
            translatedText = "";
            engineName = "";
            warnings = new List<string>();
            code = ErrorCodes.OK;
            error = null;

            if (string.IsNullOrEmpty(sourceText) || sourceText.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Source text for offline translation cannot be empty.";
                return false;
            }

            OfflinePackManifest pack;
            if (!OfflineProviderPack.TryLoadAndVerify(translatePackDir, "translate", out pack, out code, out error))
                return false;

            string safeFrom = SanitizeLang(string.IsNullOrEmpty(fromLang) ? "auto" : fromLang);
            string safeTo = SanitizeLang(string.IsNullOrEmpty(toLang) ? "en" : toLang);
            string tempIn = Path.Combine(Path.GetTempPath(), "ds-tr-in-" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                File.WriteAllText(tempIn, sourceText, new UTF8Encoding(false));
                string args = "--from " + safeFrom + " --to " + safeTo + " --input " + QuoteArg(tempIn);
                WorkerExecResult exec = OfflineProviderPack.RunBoundedWorker(pack, args, timeoutMs > 0 ? timeoutMs : 15000);
                if (!exec.Ok)
                {
                    code = exec.Code == ErrorCodes.OK ? ErrorCodes.INTERNAL_ERROR : exec.Code;
                    error = "Offline translation worker failed: " + (string.IsNullOrEmpty(exec.Stderr) ? exec.Error : exec.Stderr.Trim());
                    return false;
                }
                translatedText = (exec.Stdout ?? "").Trim();
                engineName = pack.Engine ?? pack.PackId ?? "offline_translate";
                warnings.Add("Translated strictly offline via vetted pack '" + engineName + "'; review accuracy manually and treat output as untrusted data.");
                return true;
            }
            finally
            {
                try { if (File.Exists(tempIn)) File.Delete(tempIn); } catch { }
            }
        }

        static string ConvertSimpleAlgebraToLatex(string expr)
        {
            string s = Regex.Replace(expr, @"\s+", " ").Trim();
            s = s.Replace("*", " \\cdot ");
            s = Regex.Replace(s, @"\^([A-Za-z0-9]+)", "^{$1}");
            s = Regex.Replace(s, @"_([A-Za-z0-9]+)", "_{$1}");
            s = Regex.Replace(s, @"\b([A-Za-z0-9]+)/([A-Za-z0-9]+)\b", "\\frac{$1}{$2}");
            return s;
        }

        static string ClassifySensitiveToken(string token)
        {
            if (EmailRx.IsMatch(token)) return "email";
            if (ApiKeyRx.IsMatch(token)) return "api_key_like";
            if (SsnRx.IsMatch(token)) return "ssn_like";
            if (CardRx.IsMatch(token)) return "card_like";
            return null;
        }

        static bool IsFourDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            string t = s.Trim();
            if (t.Length != 4) return false;
            for (int i = 0; i < 4; i++) if (!char.IsDigit(t[i])) return false;
            return true;
        }

        static IntRect InflateSafe(IntRect r, int pad)
        {
            int x = Math.Max(0, r.X - pad);
            int y = Math.Max(0, r.Y - pad);
            return new IntRect(x, y, r.Width + pad * 2, r.Height + pad * 2);
        }

        static OcrWordBox CloneWord(OcrWordBox w)
        {
            OcrWordBox c = new OcrWordBox();
            c.BlockNum = w.BlockNum;
            c.ParNum = w.ParNum;
            c.LineNum = w.LineNum;
            c.WordNum = w.WordNum;
            c.Bounds = w.Bounds;
            c.Confidence = w.Confidence;
            c.Text = w.Text;
            return c;
        }

        static string EscapeMarkdownCell(string val)
        {
            return (val ?? "").Replace("\\", "\\\\").Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
        }

        static bool IsSpreadsheetFormulaPrefix(char ch)
        {
            return ch == '=' || ch == '+' || ch == '-' || ch == '@' || ch == '\t' || ch == '\r';
        }

        static string SanitizeLang(string lang)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < lang.Length; i++)
            {
                char c = lang[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '+' || c == '-') sb.Append(c);
            }
            return sb.Length > 0 ? sb.ToString() : "eng";
        }

        static string QuoteArg(string p)
        {
            return "\"" + (p ?? "").Replace("\"", "\\\"") + "\"";
        }
    }
}
