using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;
using DisplayShot.Common;

namespace DisplayShot
{
    internal static class BasicCaptureHandoff
    {
        const int MaxJsonBytes = 1048576, MaxJsonDepth = 32, DefaultLeaseMinutes = 20;

        static readonly string[] ReservedDevices =
        {
            "CON", "PRN", "AUX", "NUL",
            "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
        };

        static readonly string[] AllowedReqKeys =
        {
            "schemaVersion", "protocolMajor", "protocolMinor", "edition", "requestId",
            "correlationId", "mode", "delaySeconds", "monitorIndex", "outputPath",
            "cacheRoot", "allowOverwrite", "deadlineUtc", "callerLabel", "resultFilePath"
        };

        public static bool TryGetRequestArg(string[] args, out string requestPath)
        {
            requestPath = null;
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--capture-request") { if (i + 1 < args.Length) requestPath = args[i + 1]; return true; }
                if (a != null && a.StartsWith("--capture-request=", StringComparison.Ordinal))
                {
                    requestPath = a.Substring("--capture-request=".Length);
                    return true;
                }
            }
            return false;
        }

        public static void Run(string requestPath)
        {
            Dictionary<string, object> raw;
            string reqId = "", corrId = "", resPath = "", mode = "", outPath = null, cacheRoot = null, callerLabel = null;
            bool allowOverwrite = false;
            DateTime deadlineUtc = DateTime.MinValue;
            string code, subcode, err;

            if (!TryLoadAndValidateRequest(requestPath, out raw, out reqId, out corrId, out resPath,
                out mode, out outPath, out cacheRoot, out allowOverwrite, out deadlineUtc, out callerLabel,
                out code, out subcode, out err))
            {
                if (!string.IsNullOrEmpty(resPath))
                    PublishOutcome(resPath, reqId, corrId, "error", code, subcode, err, null);
                return;
            }

            if (DateTime.UtcNow >= deadlineUtc)
            {
                PublishOutcome(resPath, reqId, corrId, "error", "INTERNAL_ERROR", "TIMEOUT", "Capture request deadline expired.", null);
                return;
            }

            if (mode != "interactive" || GetInt(raw, "delaySeconds", 0) > 0 || (raw.ContainsKey("monitorIndex") && raw["monitorIndex"] != null))
            {
                PublishOutcome(resPath, reqId, corrId, "error", "UNSUPPORTED_FEATURE", "NOT_IN_EDITION",
                    "Only interactive capture mode is supported in DisplayShot Basic.", null);
                return;
            }

            if (string.IsNullOrEmpty(outPath) && string.IsNullOrEmpty(cacheRoot))
            {
                PublishOutcome(resPath, reqId, corrId, "error", "INVALID_ARGUMENT", "SCHEMA_VALIDATION_FAILED",
                    "Request requires outputPath or cacheRoot.", null);
                return;
            }

            string resolvedOutput = null;
            if (!string.IsNullOrEmpty(outPath))
            {
                string pErr, fmt, mime;
                ImageFormat imgFmt;
                if (!TryResolveSafeLocalPath(outPath, out resolvedOutput, out pErr))
                {
                    PublishOutcome(resPath, reqId, corrId, "error", "IO_ERROR", "PATH_OUT_OF_SCOPE", pErr, null);
                    return;
                }
                if (!TryResolveFormat(resolvedOutput, out fmt, out mime, out imgFmt, out pErr))
                {
                    PublishOutcome(resPath, reqId, corrId, "error", "INVALID_ARGUMENT", null, pErr, null);
                    return;
                }
                if (File.Exists(resolvedOutput) && !allowOverwrite)
                {
                    PublishOutcome(resPath, reqId, corrId, "error", "IO_ERROR", null, "Output file already exists: " + resolvedOutput, null);
                    return;
                }
            }

            string resolvedCacheRoot = null;
            if (!string.IsNullOrEmpty(cacheRoot))
            {
                string cErr;
                if (!TryResolveSafeLocalPath(cacheRoot, out resolvedCacheRoot, out cErr))
                {
                    PublishOutcome(resPath, reqId, corrId, "error", "IO_ERROR", "PATH_OUT_OF_SCOPE", cErr, null);
                    return;
                }
                if (!EnsureDirectorySafe(resolvedCacheRoot, out cErr))
                {
                    PublishOutcome(resPath, reqId, corrId, "error", "NEEDS_WRITABLE_ROOT", "NEEDS_WRITABLE_ROOT", cErr, null);
                    return;
                }
            }

            CooperativeCaptureLease lease;
            bool reclaimed;
            if (!CooperativeCaptureLease.TryAcquire("basic", out lease, out reclaimed))
            {
                PublishOutcome(resPath, reqId, corrId, "busy", "BUSY", null, "Another DisplayShot capture is already active.", null);
                return;
            }

            using (lease)
            {
                bool timedOut;
                if (!ShowApprovalPrompt(callerLabel, resolvedOutput, resolvedCacheRoot, allowOverwrite, deadlineUtc, out timedOut))
                {
                    if (timedOut)
                        PublishOutcome(resPath, reqId, corrId, "error", "INTERNAL_ERROR", "TIMEOUT", "Capture approval prompt timed out.", null);
                    else
                        PublishOutcome(resPath, reqId, corrId, "denied", "APPROVAL_DENIED", "APPROVAL_DENIED", "User declined capture request.", null);
                    return;
                }

                if (DateTime.UtcNow >= deadlineUtc)
                {
                    PublishOutcome(resPath, reqId, corrId, "error", "INTERNAL_ERROR", "TIMEOUT", "Capture deadline expired.", null);
                    return;
                }

                bool published = false;
                OverlayForm overlay = Program.CreateOverlay();
                Timer timer = new Timer();
                timer.Interval = 250;
                timer.Tick += delegate
                {
                    if (DateTime.UtcNow >= deadlineUtc && !overlay.IsDisposed)
                    {
                        timedOut = true;
                        timer.Stop();
                        overlay.Close();
                    }
                };

                overlay.OnHandoffAccept = delegate(Bitmap cropped)
                {
                    timer.Stop();
                    published = true;
                    if (DateTime.UtcNow >= deadlineUtc)
                    {
                        PublishOutcome(resPath, reqId, corrId, "error", "INTERNAL_ERROR", "TIMEOUT", "Capture deadline expired.", null);
                        return;
                    }
                    string sCode, sSub, sErr, artJson;
                    if (!CommitHandoffBitmap(cropped, resolvedOutput, resolvedCacheRoot, allowOverwrite, out artJson, out sCode, out sSub, out sErr))
                        PublishOutcome(resPath, reqId, corrId, "error", sCode, sSub, sErr, null);
                    else
                        PublishOutcome(resPath, reqId, corrId, "completed", "OK", null, "Interactive capture completed.", artJson);
                };

                overlay.OnHandoffCancel = delegate
                {
                    timer.Stop();
                    if (published) return;
                    published = true;
                    if (timedOut)
                        PublishOutcome(resPath, reqId, corrId, "error", "INTERNAL_ERROR", "TIMEOUT", "Capture timed out.", null);
                    else
                        PublishOutcome(resPath, reqId, corrId, "cancelled", "CANCELLED", null, "User cancelled interactive capture.", null);
                };

                try
                {
                    timer.Start();
                    Application.Run(overlay);
                }
                finally
                {
                    timer.Stop();
                    timer.Dispose();
                    overlay.Dispose();
                    GC.Collect();
                }
            }
        }

        static bool ShowApprovalPrompt(string callerLabel, string resolvedOutput, string resolvedCacheRoot, bool allowOverwrite, DateTime deadlineUtc, out bool timedOut)
        {
            timedOut = false;
            string caller = string.IsNullOrEmpty(callerLabel) ? "External automation caller" : callerLabel;
            string dest = !string.IsNullOrEmpty(resolvedOutput)
                ? resolvedOutput + (allowOverwrite ? " (overwrite allowed)" : "")
                : "Temporary cache lease (" + resolvedCacheRoot + ")";

            using (Form dlg = new Form())
            using (Timer t = new Timer())
            {
                dlg.Text = "DisplayShot \u2014 Capture Request";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.MaximizeBox = false;
                dlg.MinimizeBox = false;
                dlg.StartPosition = FormStartPosition.CenterScreen;
                dlg.TopMost = true;
                dlg.BackColor = Theme.Background;
                dlg.ForeColor = Theme.Lavender;
                dlg.ClientSize = new Size(440, 196);
                dlg.Font = Theme.Ui;

                Label lblTitle = new Label();
                lblTitle.Text = "Allow region selection for sharing?";
                lblTitle.Font = Theme.UiSemibold;
                lblTitle.ForeColor = Theme.Lavender;
                lblTitle.SetBounds(20, 16, 400, 22);
                dlg.Controls.Add(lblTitle);

                Label lblBody = new Label();
                lblBody.Text = "Caller: " + caller + "\nDestination: " + dest + "\n\nOnly your confirmed selection is shared; unselected screen data is discarded.";
                lblBody.ForeColor = Theme.Muted;
                lblBody.SetBounds(20, 44, 400, 96);
                dlg.Controls.Add(lblBody);

                Button btnOk = new Button();
                btnOk.Text = "Select Region to Share";
                btnOk.DialogResult = DialogResult.OK;
                btnOk.FlatStyle = FlatStyle.Flat;
                btnOk.FlatAppearance.BorderColor = Theme.GrapeLight;
                btnOk.BackColor = Theme.Grape;
                btnOk.ForeColor = Theme.Lavender;
                btnOk.SetBounds(152, 148, 174, 32);
                dlg.Controls.Add(btnOk);

                Button btnCancel = new Button();
                btnCancel.Text = "Cancel";
                btnCancel.DialogResult = DialogResult.Cancel;
                btnCancel.FlatStyle = FlatStyle.Flat;
                btnCancel.FlatAppearance.BorderColor = Theme.Slate;
                btnCancel.BackColor = Theme.Charcoal;
                btnCancel.ForeColor = Theme.Lavender;
                btnCancel.SetBounds(336, 148, 84, 32);
                dlg.Controls.Add(btnCancel);

                dlg.AcceptButton = btnOk;
                dlg.CancelButton = btnCancel;

                bool expired = false;
                t.Interval = 250;
                t.Tick += delegate
                {
                    if (DateTime.UtcNow >= deadlineUtc)
                    {
                        expired = true;
                        t.Stop();
                        dlg.DialogResult = DialogResult.Cancel;
                        dlg.Close();
                    }
                };
                t.Start();

                DialogResult dr = dlg.ShowDialog();
                t.Stop();
                if (expired) { timedOut = true; return false; }
                return dr == DialogResult.OK;
            }
        }

        static bool CommitHandoffBitmap(
            Bitmap bmp, string resolvedOutput, string resolvedCacheRoot, bool allowOverwrite,
            out string artifactJson, out string code, out string subcode, out string error)
        {
            artifactJson = null; code = "OK"; subcode = null; error = null;
            if (bmp == null || bmp.Width <= 0 || bmp.Height <= 0) { code = "INVALID_ARGUMENT"; error = "Empty bitmap."; return false; }

            if (!string.IsNullOrEmpty(resolvedOutput))
            {
                string fmt, mime;
                ImageFormat imgFmt;
                if (!TryResolveFormat(resolvedOutput, out fmt, out mime, out imgFmt, out error)) { code = "INVALID_ARGUMENT"; return false; }
                byte[] encoded = EncodeBitmap(bmp, fmt, imgFmt);
                if (!AtomicWriteBytes(resolvedOutput, encoded, allowOverwrite, out error)) { code = "IO_ERROR"; return false; }
                string sha = Sha256Hex(encoded);
                string artId = "art_" + Guid.NewGuid().ToString("N").Substring(0, 16);
                artifactJson = BuildReceiptJson(artId, mime, resolvedOutput, bmp.Width, bmp.Height, encoded.LongLength, sha, "user_export", null);
                return true;
            }

            byte[] png = EncodeBitmap(bmp, "png", ImageFormat.Png);
            string leaseId = "art_" + Guid.NewGuid().ToString("N").Substring(0, 16);
            string leasePath;
            if (!TryResolveSafeLocalPath(Path.Combine(resolvedCacheRoot, leaseId + ".png"), out leasePath, out error))
            {
                code = "IO_ERROR"; subcode = "PATH_OUT_OF_SCOPE"; return false;
            }
            if (!AtomicWriteBytes(leasePath, png, false, out error)) { code = "IO_ERROR"; return false; }

            string leaseSha = Sha256Hex(png);
            DateTime now = DateTime.UtcNow;
            string createdUtc = now.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string expiresUtc = now.AddMinutes(DefaultLeaseMinutes).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

            if (!AppendLeaseManifest(resolvedCacheRoot, leaseId, leasePath, bmp.Width, bmp.Height, png.LongLength, leaseSha, createdUtc, expiresUtc, out error))
            {
                try { if (File.Exists(leasePath)) File.Delete(leasePath); } catch (Exception) { }
                code = "IO_ERROR"; return false;
            }

            artifactJson = BuildReceiptJson(leaseId, "image/png", leasePath, bmp.Width, bmp.Height, png.LongLength, leaseSha, "lease", expiresUtc);
            return true;
        }

        static byte[] EncodeBitmap(Bitmap src, string fmt, ImageFormat imgFmt)
        {
            bool opaque = fmt == "jpeg" || fmt == "bmp";
            using (Bitmap prep = new Bitmap(src.Width, src.Height, opaque ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(prep))
                {
                    if (opaque) g.Clear(Color.White);
                    g.CompositingMode = opaque ? CompositingMode.SourceOver : CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.DrawImage(src, new Rectangle(0, 0, src.Width, src.Height), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel);
                }
                using (MemoryStream ms = new MemoryStream())
                {
                    prep.Save(ms, imgFmt);
                    return ms.ToArray();
                }
            }
        }

        static bool TryResolveFormat(string path, out string fmt, out string mime, out ImageFormat imgFmt, out string error)
        {
            string ext = Path.GetExtension(path);
            string n = string.IsNullOrEmpty(ext) ? "" : ext.TrimStart('.').ToLowerInvariant();
            if (n == "png") { fmt = "png"; mime = "image/png"; imgFmt = ImageFormat.Png; error = null; return true; }
            if (n == "jpg" || n == "jpeg") { fmt = "jpeg"; mime = "image/jpeg"; imgFmt = ImageFormat.Jpeg; error = null; return true; }
            if (n == "bmp") { fmt = "bmp"; mime = "image/bmp"; imgFmt = ImageFormat.Bmp; error = null; return true; }
            if (n == "gif") { fmt = "gif"; mime = "image/gif"; imgFmt = ImageFormat.Gif; error = null; return true; }
            if (n == "tif" || n == "tiff") { fmt = "tiff"; mime = "image/tiff"; imgFmt = ImageFormat.Tiff; error = null; return true; }
            fmt = null; mime = null; imgFmt = null;
            error = "Unsupported output extension '" + ext + "'.";
            return false;
        }

        static void PublishOutcome(string resPath, string reqId, string corrId, string status, string code, string subcode, string message, string artifactJson)
        {
            string safePath, pErr;
            if (!TryResolveSafeLocalPath(resPath, out safePath, out pErr)) return;
            string json = "{\n"
                + "  \"schemaVersion\": \"1.0\",\n"
                + "  \"protocolMajor\": 1,\n"
                + "  \"protocolMinor\": 0,\n"
                + "  \"edition\": \"" + EditionProfile.Basic.Id + "\",\n"
                + "  \"requestId\": \"" + Esc(reqId) + "\",\n"
                + "  \"correlationId\": \"" + Esc(corrId) + "\",\n"
                + "  \"status\": \"" + Esc(status) + "\",\n"
                + "  \"code\": \"" + Esc(code) + "\",\n"
                + "  \"subcode\": " + (subcode != null ? "\"" + Esc(subcode) + "\"" : "null") + ",\n"
                + "  \"message\": \"" + Esc(message) + "\",\n"
                + "  \"artifact\": " + (artifactJson ?? "null") + "\n}\n";
            string wErr;
            AtomicWriteBytes(safePath, new UTF8Encoding(false).GetBytes(json), true, out wErr);
        }

        static string BuildReceiptJson(string id, string mime, string path, int w, int h, long bytes, string sha, string ownership, string expires)
        {
            string ws = w.ToString(CultureInfo.InvariantCulture);
            string hs = h.ToString(CultureInfo.InvariantCulture);
            return "{\n"
                + "    \"artifactId\": \"" + Esc(id) + "\",\n"
                + "    \"kind\": \"image\",\n"
                + "    \"mimeType\": \"" + Esc(mime) + "\",\n"
                + "    \"path\": \"" + Esc(path) + "\",\n"
                + "    \"widthPx\": " + ws + ",\n"
                + "    \"heightPx\": " + hs + ",\n"
                + "    \"bytes\": " + bytes.ToString(CultureInfo.InvariantCulture) + ",\n"
                + "    \"sha256\": \"" + Esc(sha) + "\",\n"
                + "    \"documentRevision\": null,\n"
                + "    \"transform\": {\"sourceWidthPx\":" + ws + ",\"sourceHeightPx\":" + hs + ",\"outputWidthPx\":" + ws + ",\"outputHeightPx\":" + hs + ",\"scaleX\":1.0,\"scaleY\":1.0,\"offsetX\":0,\"offsetY\":0},\n"
                + "    \"ownership\": \"" + Esc(ownership) + "\",\n"
                + "    \"expiresAtUtc\": " + (expires != null ? "\"" + Esc(expires) + "\"" : "null") + ",\n"
                + "    \"disclosureMode\": \"metadata_ref\",\n"
                + "    \"redacted\": false\n"
                + "  }";
        }

        static bool AppendLeaseManifest(
            string cacheRoot, string id, string path, int w, int h, long bytes, string sha, string created, string expires, out string error)
        {
            error = null;
            string manifestPath = Path.Combine(cacheRoot, "leases.json");
            List<string> items = new List<string>();
            if (File.Exists(manifestPath))
            {
                try
                {
                    string txt = File.ReadAllText(manifestPath, new UTF8Encoding(false));
                    object root;
                    string pc, ps, pe;
                    if (!string.IsNullOrEmpty(txt) && txt.Trim().Length > 0 && TryParseJson(txt, out root, out pc, out ps, out pe))
                    {
                        Dictionary<string, object> rd = root as Dictionary<string, object>;
                        List<object> arr = rd != null && rd.ContainsKey("leases") ? rd["leases"] as List<object> : null;
                        if (arr != null)
                        {
                            for (int i = 0; i < arr.Count; i++)
                            {
                                Dictionary<string, object> d = arr[i] as Dictionary<string, object>;
                                if (d != null) items.Add(SerializeLeaseEntry(
                                    GetStr(d, "artifactId"), GetStr(d, "path"), GetStr(d, "kind") ?? "image",
                                    GetStr(d, "mimeType") ?? "image/png", (int)GetInt(d, "widthPx", 0), (int)GetInt(d, "heightPx", 0),
                                    GetInt(d, "bytes", 0), GetStr(d, "sha256"), GetStr(d, "edition") ?? "",
                                    GetStr(d, "createdAtUtc"), GetStr(d, "expiresAtUtc"), GetBool(d, "redacted", false), GetBool(d, "released", false)));
                            }
                        }
                    }
                }
                catch (Exception ex) { error = "Unable to read leases.json: " + ex.Message; return false; }
            }
            items.Add(SerializeLeaseEntry(id, path, "image", "image/png", w, h, bytes, sha, EditionProfile.Basic.Id, created, expires, false, false));
            string json = "{\"schemaVersion\":\"1.0\",\"leases\":[\n" + string.Join(",\n", items.ToArray()) + "\n]}\n";
            return AtomicWriteBytes(manifestPath, new UTF8Encoding(false).GetBytes(json), true, out error);
        }

        static string SerializeLeaseEntry(string id, string path, string kind, string mime, int w, int h, long bytes, string sha, string ed, string cr, string ex, bool red, bool rel)
        {
            return "  {\"artifactId\":\"" + Esc(id) + "\",\"path\":\"" + Esc(path) + "\",\"kind\":\"" + Esc(kind)
                + "\",\"mimeType\":\"" + Esc(mime) + "\",\"widthPx\":" + w.ToString(CultureInfo.InvariantCulture)
                + ",\"heightPx\":" + h.ToString(CultureInfo.InvariantCulture) + ",\"bytes\":" + bytes.ToString(CultureInfo.InvariantCulture)
                + ",\"sha256\":\"" + Esc(sha) + "\",\"edition\":\"" + Esc(ed) + "\",\"createdAtUtc\":\"" + Esc(cr)
                + "\",\"expiresAtUtc\":\"" + Esc(ex) + "\",\"redacted\":" + (red ? "true" : "false") + ",\"released\":" + (rel ? "true" : "false") + "}";
        }

        static bool TryLoadAndValidateRequest(
            string reqPath, out Dictionary<string, object> obj, out string reqId, out string corrId, out string resPath,
            out string mode, out string outPath, out string cacheRoot, out bool overwrite, out DateTime deadlineUtc, out string callerLabel,
            out string code, out string subcode, out string error)
        {
            obj = null; reqId = ""; corrId = ""; resPath = null; mode = ""; outPath = null; cacheRoot = null;
            overwrite = false; deadlineUtc = DateTime.MinValue; callerLabel = null; code = "OK"; subcode = null; error = null;

            string fullReq;
            if (!TryResolveSafeLocalPath(reqPath, out fullReq, out error)) { code = "IO_ERROR"; subcode = "PATH_OUT_OF_SCOPE"; return false; }
            if (!File.Exists(fullReq)) { code = "IO_ERROR"; error = "Capture request file does not exist."; return false; }
            string text;
            try
            {
                if (new FileInfo(fullReq).Length > MaxJsonBytes) { code = "LIMIT_EXCEEDED"; error = "Request exceeds 1 MiB."; return false; }
                text = File.ReadAllText(fullReq, new UTF8Encoding(false));
            }
            catch (Exception ex) { code = "IO_ERROR"; error = ex.Message; return false; }

            object parsed;
            if (!TryParseJson(text, out parsed, out code, out subcode, out error)) return false;
            obj = parsed as Dictionary<string, object>;
            if (obj == null) { code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; error = "Request must be JSON object."; return false; }

            reqId = GetStr(obj, "requestId") ?? "";
            corrId = GetStr(obj, "correlationId") ?? "";
            resPath = GetStr(obj, "resultFilePath");

            foreach (string k in obj.Keys)
            {
                if (Array.IndexOf(AllowedReqKeys, k) < 0)
                {
                    code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; error = "Unknown property '" + k + "'."; return false;
                }
            }

            string sv = GetStr(obj, "schemaVersion");
            if (sv == null) { code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; error = "Missing schemaVersion."; return false; }
            if (sv != "1.0") { code = "VERSION_MISMATCH"; error = "Unsupported schemaVersion."; return false; }

            if (!HasInt(obj, "protocolMajor", 0, int.MaxValue) || !HasInt(obj, "protocolMinor", 0, int.MaxValue))
            {
                code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; error = "Invalid protocol version."; return false;
            }
            string vCode, vErr;
            if (!ProtocolCompatibility.IsCompatible(EditionProfile.Basic.ProtocolMajor, EditionProfile.Basic.ProtocolMinor,
                (int)GetInt(obj, "protocolMajor", -1), (int)GetInt(obj, "protocolMinor", -1), out vCode, out vErr))
            {
                code = vCode; error = vErr; return false;
            }

            string ed = GetStr(obj, "edition");
            if (string.IsNullOrEmpty(ed) || !ProtocolCompatibility.EditionMatches(EditionKind.Basic, ed, out vCode, out vErr))
            {
                code = "EDITION_MISMATCH"; error = vErr ?? "Invalid edition."; return false;
            }
            if (string.IsNullOrEmpty(reqId)) { code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; error = "Missing requestId."; return false; }

            mode = GetStr(obj, "mode");
            if (mode != "interactive" && mode != "delay" && mode != "monitor" && mode != "repeat")
            {
                code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; error = "Invalid mode."; return false;
            }

            outPath = GetOptStr(obj, "outputPath", out error);
            if (error != null) { code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; return false; }
            cacheRoot = GetOptStr(obj, "cacheRoot", out error);
            if (error != null) { code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; return false; }
            callerLabel = GetOptStr(obj, "callerLabel", out error);
            if (error != null) { code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; return false; }

            if (obj.ContainsKey("allowOverwrite") && obj["allowOverwrite"] != null)
            {
                if (!(obj["allowOverwrite"] is bool)) { code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; error = "Invalid allowOverwrite."; return false; }
                overwrite = (bool)obj["allowOverwrite"];
            }

            string dl = GetStr(obj, "deadlineUtc");
            if (string.IsNullOrEmpty(dl) || !DateTime.TryParse(dl, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out deadlineUtc))
            {
                code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; error = "Invalid deadlineUtc."; return false;
            }
            if (string.IsNullOrEmpty(resPath))
            {
                code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; error = "Missing resultFilePath."; return false;
            }
            return true;
        }

        static string GetStr(Dictionary<string, object> d, string k) { object o; return d.TryGetValue(k, out o) ? o as string : null; }
        static string GetOptStr(Dictionary<string, object> d, string k, out string err)
        {
            err = null; object o;
            if (!d.TryGetValue(k, out o) || o == null) return null;
            if (o is string) return (string)o;
            err = "Invalid string '" + k + "'."; return null;
        }
        static bool HasInt(Dictionary<string, object> d, string k, long min, long max)
        {
            object o; if (!d.TryGetValue(k, out o) || !(o is long)) return false;
            long v = (long)o; return v >= min && v <= max;
        }
        static long GetInt(Dictionary<string, object> d, string k, long def) { object o; return d.TryGetValue(k, out o) && o is long ? (long)o : def; }
        static bool GetBool(Dictionary<string, object> d, string k, bool def) { object o; return d.TryGetValue(k, out o) && o is bool ? (bool)o : def; }

        static bool TryResolveSafeLocalPath(string path, out string fullPath, out string error)
        {
            fullPath = null; error = null;
            if (string.IsNullOrEmpty(path) || path.Trim().Length == 0) { error = "Empty path."; return false; }
            for (int i = 0; i < path.Length; i++) if (path[i] < 0x20) { error = "Control character in path."; return false; }
            string t = path.Trim();
            if (t.StartsWith("\\\\", StringComparison.Ordinal) || t.StartsWith("//", StringComparison.Ordinal) || t.IndexOf("://", StringComparison.Ordinal) >= 0)
            { error = "UNC/device/URI paths are not allowed."; return false; }
            string[] segs = t.Split(new char[] { '\\', '/' });
            for (int i = 0; i < segs.Length; i++)
            {
                string seg = segs[i];
                if (string.IsNullOrEmpty(seg) || (seg.Length == 2 && char.IsLetter(seg[0]) && seg[1] == ':')) continue;
                string c = seg.TrimEnd(' ', '.');
                int dot = c.IndexOf('.');
                string b = (dot >= 0 ? c.Substring(0, dot) : c).TrimEnd(' ');
                for (int r = 0; r < ReservedDevices.Length; r++)
                    if (string.Equals(b, ReservedDevices[r], StringComparison.OrdinalIgnoreCase)) { error = "Reserved device name."; return false; }
            }
            try { fullPath = Path.GetFullPath(t); }
            catch (Exception ex) { error = ex.Message; return false; }
            return CheckNoReparsePoint(fullPath, out error);
        }

        static bool EnsureDirectorySafe(string dir, out string error)
        {
            error = null;
            if (File.Exists(dir)) { error = "Cache root is a file."; return false; }
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); }
            catch (Exception ex) { error = ex.Message; return false; }
            return CheckNoReparsePoint(dir, out error);
        }

        static bool CheckNoReparsePoint(string path, out string error)
        {
            error = null;
            try
            {
                if ((File.Exists(path) || Directory.Exists(path)) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                { error = "Reparse point not allowed."; return false; }
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        static bool AtomicWriteBytes(string fullPath, byte[] data, bool allowOverwrite, out string error)
        {
            error = null;
            string parent = Path.GetDirectoryName(fullPath);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) { error = "Parent directory missing."; return false; }
            if (!CheckNoReparsePoint(parent, out error) || !CheckNoReparsePoint(fullPath, out error)) return false;
            if (File.Exists(fullPath) && !allowOverwrite) { error = "File exists and overwrite disabled."; return false; }
            string tmp = Path.Combine(parent, ".ds_tmp_" + Guid.NewGuid().ToString("N"));
            try
            {
                using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    if (data.Length > 0) fs.Write(data, 0, data.Length);
                    fs.Flush(true);
                }
                if (File.Exists(fullPath))
                {
                    if (!allowOverwrite) { error = "File exists."; return false; }
                    File.Replace(tmp, fullPath, null, true);
                }
                else File.Move(tmp, fullPath);
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
            finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { } }
        }

        static string Sha256Hex(byte[] data)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(data);
                StringBuilder sb = new StringBuilder(h.Length * 2);
                for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        static string Esc(string s)
        {
            if (s == null) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '"') sb.Append("\\\"");
                else if (c == '\\') sb.Append("\\\\");
                else if (c == '\n') sb.Append("\\n");
                else if (c == '\r') sb.Append("\\r");
                else if (c == '\t') sb.Append("\\t");
                else if (c < 0x20 || c == 0x7F) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            }
            return sb.ToString();
        }

        sealed class JsonReader
        {
            readonly string _s;
            int _p;
            public JsonReader(string s) { _s = s; }

            public object ParseRoot()
            {
                Ws(); object v = Val(0); Ws();
                if (_p < _s.Length) throw new FormatException("Trailing content.");
                return v;
            }
            void Ws() { while (_p < _s.Length && (_s[_p] == ' ' || _s[_p] == '\t' || _s[_p] == '\r' || _s[_p] == '\n')) _p++; }
            object Val(int d)
            {
                if (_p >= _s.Length) throw new FormatException("EOF.");
                char c = _s[_p];
                if (c == '{') return Obj(d + 1);
                if (c == '[') return Arr(d + 1);
                if (c == '"') return Str();
                if (c == 't' && Match("true")) return true;
                if (c == 'f' && Match("false")) return false;
                if (c == 'n' && Match("null")) return null;
                if (c == '-' || (c >= '0' && c <= '9')) return Num();
                throw new FormatException("Bad token.");
            }
            bool Match(string lit)
            {
                if (_p + lit.Length <= _s.Length && string.CompareOrdinal(_s, _p, lit, 0, lit.Length) == 0) { _p += lit.Length; return true; }
                return false;
            }
            Dictionary<string, object> Obj(int d)
            {
                if (d > MaxJsonDepth) throw new InvalidOperationException();
                _p++; Ws();
                Dictionary<string, object> m = new Dictionary<string, object>(StringComparer.Ordinal);
                if (_p < _s.Length && _s[_p] == '}') { _p++; return m; }
                while (true)
                {
                    Ws(); if (_p >= _s.Length || _s[_p] != '"') throw new FormatException("Key.");
                    string k = Str();
                    if (m.ContainsKey(k)) throw new InvalidDataException(k);
                    Ws(); if (_p >= _s.Length || _s[_p] != ':') throw new FormatException(":");
                    _p++; Ws(); m[k] = Val(d); Ws();
                    if (_p >= _s.Length) throw new FormatException("}");
                    if (_s[_p] == '}') { _p++; return m; }
                    if (_s[_p] == ',') { _p++; continue; }
                    throw new FormatException(",");
                }
            }
            List<object> Arr(int d)
            {
                if (d > MaxJsonDepth) throw new InvalidOperationException();
                _p++; Ws();
                List<object> a = new List<object>();
                if (_p < _s.Length && _s[_p] == ']') { _p++; return a; }
                while (true)
                {
                    Ws(); a.Add(Val(d)); Ws();
                    if (_p >= _s.Length) throw new FormatException("]");
                    if (_s[_p] == ']') { _p++; return a; }
                    if (_s[_p] == ',') { _p++; continue; }
                    throw new FormatException(",");
                }
            }
            string Str()
            {
                _p++; StringBuilder sb = new StringBuilder();
                while (_p < _s.Length)
                {
                    char c = _s[_p++];
                    if (c == '"') return sb.ToString();
                    if (c < 0x20) throw new FormatException("Ctrl.");
                    if (c == '\\')
                    {
                        if (_p >= _s.Length) throw new FormatException("Esc.");
                        char e = _s[_p++];
                        if (e == '"' || e == '\\' || e == '/') sb.Append(e);
                        else if (e == 'b') sb.Append('\b');
                        else if (e == 'f') sb.Append('\f');
                        else if (e == 'n') sb.Append('\n');
                        else if (e == 'r') sb.Append('\r');
                        else if (e == 't') sb.Append('\t');
                        else if (e == 'u' && _p + 4 <= _s.Length) { sb.Append((char)Convert.ToInt32(_s.Substring(_p, 4), 16)); _p += 4; }
                        else throw new FormatException("Esc.");
                    }
                    else sb.Append(c);
                }
                throw new FormatException("Str.");
            }
            object Num()
            {
                int st = _p; bool fl = false;
                if (_s[_p] == '-') _p++;
                while (_p < _s.Length && _s[_p] >= '0' && _s[_p] <= '9') _p++;
                if (_p < _s.Length && _s[_p] == '.') { fl = true; _p++; while (_p < _s.Length && _s[_p] >= '0' && _s[_p] <= '9') _p++; }
                if (_p < _s.Length && (_s[_p] == 'e' || _s[_p] == 'E')) { fl = true; _p++; if (_p < _s.Length && (_s[_p] == '+' || _s[_p] == '-')) _p++; while (_p < _s.Length && _s[_p] >= '0' && _s[_p] <= '9') _p++; }
                string r = _s.Substring(st, _p - st);
                if (!fl) return long.Parse(r, NumberStyles.Integer, CultureInfo.InvariantCulture);
                double dv = double.Parse(r, NumberStyles.Float, CultureInfo.InvariantCulture);
                if (double.IsNaN(dv) || double.IsInfinity(dv)) throw new FormatException("NaN.");
                return dv;
            }
        }

        static bool TryParseJson(string text, out object value, out string code, out string subcode, out string error)
        {
            value = null; code = "OK"; subcode = null; error = null;
            if (Encoding.UTF8.GetByteCount(text) > MaxJsonBytes) { code = "LIMIT_EXCEEDED"; error = "JSON exceeds 1 MiB."; return false; }
            try { value = new JsonReader(text).ParseRoot(); return true; }
            catch (InvalidOperationException) { code = "LIMIT_EXCEEDED"; error = "JSON depth exceeded."; return false; }
            catch (InvalidDataException ex) { code = "INVALID_ARGUMENT"; subcode = "DUPLICATE_KEY"; error = "Duplicate key: " + ex.Message; return false; }
            catch (Exception ex) { code = "INVALID_ARGUMENT"; subcode = "SCHEMA_VALIDATION_FAILED"; error = ex.Message; return false; }
        }
    }
}
