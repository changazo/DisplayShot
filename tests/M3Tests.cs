using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;
using DisplayShot.Eccentric.Ui;

namespace DisplayShot.Tests
{
    internal static class M3Tests
    {
        static int passed;
        static int failed;

        static void Check(string name, bool condition, string detail)
        {
            if (condition) { passed++; Console.WriteLine("PASS: " + name); }
            else { failed++; Console.WriteLine("FAIL: " + name + (string.IsNullOrEmpty(detail) ? "" : " -- " + detail)); }
        }

        static int Main(string[] args)
        {
            string repo = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
            string eccCli = Path.Combine(repo, "bin", "DisplayShot.Eccentric.Cli.exe");
            string gridFixture = Path.Combine(repo, "tests", "fixtures", "generated", "geometry", "color_grid.png");

            TestRendererAndRedactionPixels();
            TestWave6Regressions();
            TestDocumentRevisionsAndSteps();
            TestPinsAndHistory();
            TestLivePaperReadingSessionViaCliPipe(eccCli, gridFixture);

            Console.WriteLine("M3 Summary: " + passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        static void TestRendererAndRedactionPixels()
        {
            using (Bitmap src = new Bitmap(200, 120, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(src)) g.Clear(Color.White);
                // 1. Self-intersecting highlighter stroke (X shape): center intersection must match single stroke!
                AnnotationObject hl = new AnnotationObject();
                hl.Id = "ann_hl";
                hl.Kind = AnnotationKind.Highlight;
                hl.ColorArgb = Color.FromArgb(255, 255, 255, 0).ToArgb();
                hl.ColorHex = "#FFFF00";
                hl.WidthPx = 16;
                hl.Opacity = 0.5;
                hl.Points = new List<Point> { new Point(20, 60), new Point(120, 60), new Point(70, 20), new Point(70, 100) };

                // 2. Opaque redaction + cosmetic blur
                AnnotationObject red = new AnnotationObject();
                red.Id = "ann_red";
                red.Kind = AnnotationKind.Redact;
                red.X = 140; red.Y = 20; red.Width = 40; red.Height = 40;
                red.ColorArgb = Color.Black.ToArgb();
                red.ColorHex = "#000000";

                AnnotationObject blur = new AnnotationObject();
                blur.Id = "ann_blur";
                blur.Kind = AnnotationKind.Blur;
                blur.X = 10; blur.Y = 10; blur.Width = 20; blur.Height = 20;
                blur.BlurRadius = 4;

                EccentricRenderResult res = EccentricRenderer.Render(src, new List<AnnotationObject> { hl, blur, red });
                try
                {
                    Color singlePx = res.Image.GetPixel(35, 60);
                    Color crossPx = res.Image.GetPixel(70, 60);
                    Check("M3-REN-01 highlighter no self-overlap double-darkening",
                        singlePx.R == crossPx.R && singlePx.G == crossPx.G && singlePx.B == crossPx.B && singlePx.B < 200,
                        "single=" + singlePx + " cross=" + crossPx);
                    Check("M3-REN-02 redaction verified 100% opaque", res.ContainsRedactions && res.RedactionVerified, "");
                    Color redPx = res.Image.GetPixel(155, 35);
                    Check("M3-REN-03 redaction pixel is exact opaque black", redPx.A == 255 && redPx.R == 0 && redPx.G == 0 && redPx.B == 0, redPx.ToString());
                    Check("M3-REN-04 cosmetic blur emits non-redaction warning", res.HasCosmeticBlurOrPixelate && res.Warnings.Count > 0, "");
                }
                finally
                {
                    if (res != null && res.Image != null) res.Image.Dispose();
                }
            }
        }

        static void TestDocumentRevisionsAndSteps()
        {
            using (Bitmap src = new Bitmap(300, 200, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(src)) g.Clear(Color.Navy);
                using (EccentricDocument doc = new EccentricDocument(src, "doc_test", "abc", false, "sess_1"))
                {
                    JsonValue ops = StrictJson.Parse("[{\"op\":\"add\",\"object\":{\"kind\":\"step\",\"geometry\":{\"x\":40,\"y\":40},\"style\":{\"color\":\"#ED1C24\",\"fontSizePx\":16}}},{\"op\":\"add\",\"object\":{\"kind\":\"step\",\"geometry\":{\"x\":120,\"y\":40},\"style\":{\"color\":\"#ED1C24\",\"fontSizePx\":16}}}]");
                    List<string> ids;
                    bool replayed;
                    string code, err;
                    bool ok = doc.ApplyAgentBatch(0, "req_1", ops, out ids, out replayed, out code, out err);
                    Check("M3-DOC-01 agent adds two steps rev 0->1", ok && doc.Revision == 1 && ids.Count == 2, err);
                    Check("M3-DOC-02 auto step numbering 1,2", doc.Objects[0].StepNumber == 1 && doc.Objects[1].StepNumber == 2, "");

                    // User deletes step 1 -> user edit increments rev to 2 and renumbers remaining step to 1!
                    JsonValue delOp = StrictJson.Parse("[{\"op\":\"delete\",\"id\":\"" + ids[0] + "\"}]");
                    List<string> delIds;
                    bool uok = doc.ApplyUserBatch(delOp, out delIds, out code, out err);
                    Check("M3-DOC-03 user edit wins & renumbers remaining step to 1", uok && doc.Revision == 2 && doc.Objects.Count == 1 && doc.Objects[0].StepNumber == 1, err);

                    // Stale agent edit expecting rev 1 fails with REVISION_CONFLICT!
                    bool staleOk = doc.ApplyAgentBatch(1, "req_2", ops, out ids, out replayed, out code, out err);
                    Check("M3-DOC-04 stale agent batch rejected with REVISION_CONFLICT", !staleOk && code == ErrorCodes.REVISION_CONFLICT && doc.Objects.Count == 1, code);

                    // Undo increments revision monotonically to 3 and restores both steps
                    bool undoOk = doc.Undo(2, out code, out err);
                    Check("M3-DOC-05 undo increments revision to 3 & restores steps", undoOk && doc.Revision == 3 && doc.Objects.Count == 2 && doc.Objects[1].StepNumber == 2, err);
                }
            }
        }

        static void TestPinsAndHistory()
        {
            PinStateStore pins = new PinStateStore();
            pins.RecoveryRouteAvailable = false;
            PinRecord pin;
            string code, err;
            bool ok = pins.CreatePin(PinKind.Image, PinOwnerKind.AgentSession, "sess_a", "doc_1", 1, PinFollowMode.StaticSnapshot, "/tmp/a.png", null, null, new IntRect(10, 10, 100, 80), 100, 80, out pin, out code, out err);
            Check("M3-PIN-01 create agent pin succeeds", ok && pin != null, err);

            PinRecord upd;
            bool ctBlocked = pins.TryUpdatePin(pin.PinId, PinOwnerKind.AgentSession, "sess_a", null, null, null, null, true, null, null, out upd, out code, out err);
            Check("M3-PIN-02 click-through refused without recovery route", !ctBlocked && code == ErrorCodes.UNSUPPORTED_FEATURE, code);

            pins.RecoveryRouteAvailable = true;
            bool ctAllowed = pins.TryUpdatePin(pin.PinId, PinOwnerKind.AgentSession, "sess_a", null, null, null, null, true, null, null, out upd, out code, out err);
            Check("M3-PIN-03 click-through allowed when recovery route active", ctAllowed && upd.ClickThrough, err);
            pins.OnRecoveryRouteLost();
            PinRecord afterLoss;
            pins.TryGetPin(pin.PinId, PinOwnerKind.User, null, out afterLoss, out code, out err);
            Check("M3-PIN-04 recovery route loss auto-restores click-through=false", !afterLoss.ClickThrough, "");

            pins.UserAdoptPin(pin.PinId);
            bool agentAfterAdopt = pins.TryUpdatePin(pin.PinId, PinOwnerKind.AgentSession, "sess_a", null, 0.5, null, null, null, null, null, out upd, out code, out err);
            Check("M3-PIN-05 user adopt yields NOT_OWNER for agent", !agentAfterAdopt && code == ErrorCodes.NOT_OWNER, code);
            pins.CloseAllForSession("sess_a");
            Check("M3-PIN-06 session end preserves user-adopted pin", pins.ListPins(PinOwnerKind.User, null).Count == 1, "");

            // Off-screen recovery
            PinRecord off;
            pins.CreatePin(PinKind.TextCard, PinOwnerKind.User, null, null, 0, PinFollowMode.StaticSnapshot, null, "Hello", null, new IntRect(5000, 5000, 200, 100), 200, 100, out off, out code, out err);
            pins.RecoverOffscreenPins(new[] { new IntRect(0, 0, 1920, 1080) });
            PinRecord recovered;
            pins.TryGetPin(off.PinId, PinOwnerKind.User, null, out recovered, out code, out err);
            Check("M3-PIN-07 off-screen pin recovered onto primary monitor", recovered.Bounds.X < 1920 && recovered.Bounds.Y < 1080, recovered.Bounds.ToString());

            // History store quotas & default session-only
            string tmp = Path.Combine(Path.GetTempPath(), "ds-m3-his-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string spool = Path.Combine(tmp, "spool");
                string kept = Path.Combine(tmp, "kept");
                HistoryStore hs = new HistoryStore(spool, kept);
                Check("M3-HIS-01 default retention mode is SessionOnly", hs.Mode == HistoryRetentionMode.SessionOnly, hs.Mode.ToString());
                hs.MaxKeptCount = 1;
                byte[] samplePng;
                using (Bitmap b = new Bitmap(32, 32))
                using (MemoryStream ms = new MemoryStream())
                {
                    b.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                    samplePng = ms.ToArray();
                }
                HistoryEntry e1, e2, k1, k2;
                Check("M3-HIS-02 add capture 1", hs.AddCapture(samplePng, 32, 32, true, "cap1", null, out e1, out code, out err), err);
                Check("M3-HIS-03 add capture 2", hs.AddCapture(samplePng, 32, 32, false, "cap2", null, out e2, out code, out err), err);
                Check("M3-HIS-04 keep entry 1 succeeds", hs.KeepEntry(e1.EntryId, out k1, out code, out err), err);
                Check("M3-HIS-05 keep entry 2 refused when kept quota full", !hs.KeepEntry(e2.EntryId, out k2, out code, out err) && code == ErrorCodes.LIMIT_EXCEEDED, code);
                hs.ClearRecent();
                Check("M3-HIS-06 clear recent preserves kept entry", hs.ListForHumanUi().Count == 1 && hs.ListForHumanUi()[0].EntryId == e1.EntryId, "");
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        static void TestLivePaperReadingSessionViaCliPipe(string eccCli, string gridFixture)
        {
            string tmp = Path.Combine(Path.GetTempPath(), "ds-m3-live-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string ws = Path.Combine(tmp, "paper-notes");
                string profile = Path.Combine(tmp, "profile");
                string cache = Path.Combine(tmp, "cache");
                Directory.CreateDirectory(ws);
                Directory.CreateDirectory(profile);
                Directory.CreateDirectory(cache);

                string pageImg = Path.Combine(ws, "page1.png");
                File.Copy(gridFixture, pageImg);

                string pipeName = LocalPipeIpc.BuildPipeName(profile);
                SessionManager sm = new SessionManager();
                PinStateStore pins = new PinStateStore();
                pins.RecoveryRouteAvailable = true;
                HistoryStore history = new HistoryStore(Path.Combine(profile, "spool"), Path.Combine(profile, "kept"));
                ArtifactLeaseStore leases = new ArtifactLeaseStore(cache);

                using (EccentricIpcHost host = new EccentricIpcHost(
                    pipeName,
                    Path.Combine(profile, "DisplayShot.Eccentric.exe"),
                    profile,
                    sm,
                    pins,
                    history,
                    leases,
                    null,
                    null,
                    delegate(SessionGrant g) { return true; }))
                {
                    host.Start();

                    // 1. Agent requests visible session once via REAL DisplayShot.Eccentric.Cli.exe!
                    int rc;
                    JsonValue resp = RunCli(eccCli, new[] { "session", "request", "--profile", profile, "--pipe", pipeName, "--workspace", ws, "--label", "Paper notes", "--json" }, out rc);
                    string sessionId = resp != null && resp.Get("data") != null && resp.Get("data").Get("sessionId") != null ? resp.Get("data").Get("sessionId").StringValue : null;
                    Check("M3-LIVE-01 CLI session.request approved over named pipe", rc == 0 && !string.IsNullOrEmpty(sessionId), resp != null ? StrictJson.Serialize(resp) : "null");

                    // 2. Import page image into live Eccentric document
                    resp = RunCli(eccCli, new[] { "document", "import", "--profile", profile, "--pipe", pipeName, "--session", sessionId, "--workspace", ws, "--input", pageImg, "--json" }, out rc);
                    string docId = resp != null && resp.Get("data") != null && resp.Get("data").Get("documentId") != null ? resp.Get("data").Get("documentId").StringValue : null;
                    Check("M3-LIVE-02 CLI document.import creates live doc rev 0", rc == 0 && !string.IsNullOrEmpty(docId), resp != null ? StrictJson.Serialize(resp) : "null");

                    // 3. Apply highlight + text capsule (rev 0 -> 1) WITHOUT second approval!
                    string ops1 = Path.Combine(ws, "ops1.json");
                    File.WriteAllText(ops1, "[{\"op\":\"add\",\"object\":{\"kind\":\"highlight\",\"geometry\":{\"points\":[[20,40],[240,40]]},\"style\":{\"color\":\"#F7D84B\",\"widthPx\":16,\"opacity\":0.35}}},{\"op\":\"add\",\"object\":{\"kind\":\"text\",\"geometry\":{\"x\":20,\"y\":80},\"text\":\"Key limitation\",\"style\":{\"color\":\"#FFFFFF\",\"background\":\"#42364F\",\"fontSizePx\":18}}}]");
                    resp = RunCli(eccCli, new[] { "document", "apply", "--profile", profile, "--pipe", pipeName, "--session", sessionId, "--document", docId, "--expected-revision", "0", "--ops", ops1, "--request-id", "paper-edit-1", "--json" }, out rc);
                    Check("M3-LIVE-03 CLI document.apply rev 0->1 succeeds", rc == 0 && resp.Get("data").Get("revision").IntValue == 1, resp != null ? StrictJson.Serialize(resp) : "null");

                    // 4. Create session-owned pin referencing revision 1
                    resp = RunCli(eccCli, new[] { "pin", "create", "--profile", profile, "--pipe", pipeName, "--session", sessionId, "--document", docId, "--revision", "1", "--json" }, out rc);
                    string pinId = resp != null && resp.Get("data") != null && resp.Get("data").Get("pinId") != null ? resp.Get("data").Get("pinId").StringValue : null;
                    Check("M3-LIVE-04 CLI pin.create succeeds for rev 1", rc == 0 && !string.IsNullOrEmpty(pinId), resp != null ? StrictJson.Serialize(resp) : "null");

                    // 5. User closes the pin; subsequent agent update MUST get PIN_CLOSED and NOT recreate!
                    string cErr, cMsg;
                    pins.ClosePin(pinId, PinOwnerKind.User, null, out cErr, out cMsg);
                    resp = RunCli(eccCli, new[] { "pin", "update", "--profile", profile, "--pipe", pipeName, "--session", sessionId, "--pin", pinId, "--opacity", "0.7", "--json" }, out rc);
                    string errCode = resp != null && resp.Get("code") != null ? resp.Get("code").StringValue : "";
                    string subCode = resp != null && resp.Get("subcode") != null ? resp.Get("subcode").StringValue : "";
                    Check("M3-LIVE-05 user-closed pin returns PIN_CLOSED and stays closed", rc != 0 && (errCode == "PIN_CLOSED" || subCode == "PIN_CLOSED"), resp != null ? StrictJson.Serialize(resp) : "null");

                    // 6. Export clean PNG from live session document
                    string outPng = Path.Combine(ws, "annotated.png");
                    resp = RunCli(eccCli, new[] { "image", "export", "--profile", profile, "--pipe", pipeName, "--session", sessionId, "--document", docId, "--revision", "1", "--output", outPng, "--json" }, out rc);
                    Check("M3-LIVE-06 CLI image.export from live doc writes annotated PNG", rc == 0 && File.Exists(outPng), resp != null ? StrictJson.Serialize(resp) : "null");

                    // 7. End session -> subsequent document.info MUST fail SESSION_EXPIRED (exit 9), while exported PNG survives!
                    resp = RunCli(eccCli, new[] { "session", "end", "--profile", profile, "--pipe", pipeName, "--session", sessionId, "--json" }, out rc);
                    Check("M3-LIVE-07 CLI session.end succeeds", rc == 0, resp != null ? StrictJson.Serialize(resp) : "null");

                    resp = RunCli(eccCli, new[] { "document", "info", "--profile", profile, "--pipe", pipeName, "--session", sessionId, "--document", docId, "--json" }, out rc);
                    Check("M3-LIVE-08 ended session rejects further calls (exit 9) & export survives", rc == 9 && File.Exists(outPng), resp != null ? StrictJson.Serialize(resp) : "null");
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        static void TestWave6Regressions()
        {
            // P0-01: Region-mutating primitives MUST leave every pixel outside target rect(s) 100% untouched (zero (0,0) ghost-stamp or band-zeroing!)
            using (Bitmap src = new Bitmap(320, 240, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                for (int y = 0; y < 240; y++)
                {
                    for (int x = 0; x < 320; x++)
                    {
                        Color c;
                        if (x < 32 && y < 32) c = Color.FromArgb(255, 255, 0, 0);
                        else if (x >= 288 && y < 32) c = Color.FromArgb(255, 0, 255, 0);
                        else if (x < 32 && y >= 208) c = Color.FromArgb(255, 0, 0, 255);
                        else if (x >= 288 && y >= 208) c = Color.FromArgb(255, 255, 255, 0);
                        else c = Color.FromArgb(255, (x * 3) % 255, (y * 5) % 255, ((x + y) * 7) % 255);
                        src.SetPixel(x, y, c);
                    }
                }

                Rectangle edgeRect = new Rectangle(260, 196, 60, 44); // x+w == 320, y+h == 240

                // 1. CommonRenderer.RenderBasicPlan pixelate
                AnnotationPlan pixPlan = new AnnotationPlan();
                AnnotationObject pix = new AnnotationObject();
                pix.Id = "pix_edge";
                pix.Kind = AnnotationKind.Pixelate;
                pix.X = edgeRect.X; pix.Y = edgeRect.Y; pix.Width = edgeRect.Width; pix.Height = edgeRect.Height;
                pix.BlockSize = 8;
                pixPlan.Objects.Add(pix);
                SourceToOutputTransform pixTr;
                using (Bitmap pixOut = CommonRenderer.RenderBasicPlan(src, pixPlan, out pixTr))
                {
                    int bad = CountUnexpectedDiffsOutside(src, pixOut, new Rectangle[] { edgeRect });
                    Check("W6-P0-01a Basic pixelate at bottom-right leaves 0 pixels changed outside rect (origin intact)", bad == 0, "unexpectedDiffs=" + bad + " origin=" + pixOut.GetPixel(0, 0));
                }

                // 2. EccentricRenderer.Render redact (2 varied-size non-origin boxes)
                Rectangle red2 = new Rectangle(120, 80, 90, 22);
                AnnotationObject r1 = new AnnotationObject();
                r1.Id = "r1"; r1.Kind = AnnotationKind.Redact;
                r1.X = edgeRect.X; r1.Y = edgeRect.Y; r1.Width = edgeRect.Width; r1.Height = edgeRect.Height;
                r1.ColorArgb = Color.Black.ToArgb(); r1.ColorHex = "#000000";
                AnnotationObject r2 = new AnnotationObject();
                r2.Id = "r2"; r2.Kind = AnnotationKind.Redact;
                r2.X = red2.X; r2.Y = red2.Y; r2.Width = red2.Width; r2.Height = red2.Height;
                r2.ColorArgb = Color.Black.ToArgb(); r2.ColorHex = "#000000";
                using (EccentricRenderResult rr = EccentricRenderer.Render(src, new List<AnnotationObject> { r1, r2 }))
                {
                    int bad = CountUnexpectedDiffsOutside(src, rr.Image, new Rectangle[] { edgeRect, red2 });
                    Check("W6-P0-01b Eccentric redact leaves 0 pixels changed outside boxes & verifies opaque coverage", bad == 0 && rr.RedactionVerified, "unexpectedDiffs=" + bad + " verified=" + rr.RedactionVerified + " origin=" + rr.Image.GetPixel(0, 0));
                }

                // 3. EccentricRenderer.Render blur (opacity=1.0)
                AnnotationObject bFull = new AnnotationObject();
                bFull.Id = "b_full"; bFull.Kind = AnnotationKind.Blur;
                bFull.X = edgeRect.X; bFull.Y = edgeRect.Y; bFull.Width = edgeRect.Width; bFull.Height = edgeRect.Height;
                bFull.BlurRadius = 6; bFull.Opacity = 1.0; bFull.HasExplicitOpacity = true;
                using (EccentricRenderResult rr = EccentricRenderer.Render(src, new List<AnnotationObject> { bFull }))
                {
                    int bad = CountUnexpectedDiffsOutside(src, rr.Image, new Rectangle[] { edgeRect });
                    Check("W6-P0-01c Eccentric blur (opacity=1.0) leaves 0 pixels changed outside rect (no top-band zeroing)", bad == 0, "unexpectedDiffs=" + bad + " (60,0)=" + rr.Image.GetPixel(60, 0));
                }

                // 4. EccentricRenderer.Render blur (opacity=0.5)
                AnnotationObject bHalf = new AnnotationObject();
                bHalf.Id = "b_half"; bHalf.Kind = AnnotationKind.Blur;
                bHalf.X = edgeRect.X; bHalf.Y = edgeRect.Y; bHalf.Width = edgeRect.Width; bHalf.Height = edgeRect.Height;
                bHalf.BlurRadius = 6; bHalf.Opacity = 0.5; bHalf.HasExplicitOpacity = true;
                using (EccentricRenderResult rr = EccentricRenderer.Render(src, new List<AnnotationObject> { bHalf }))
                {
                    int bad = CountUnexpectedDiffsOutside(src, rr.Image, new Rectangle[] { edgeRect });
                    Check("W6-P0-01d Eccentric blur (opacity=0.5) leaves 0 pixels changed outside rect", bad == 0, "unexpectedDiffs=" + bad + " origin=" + rr.Image.GetPixel(0, 0));
                }
            }

            // P1-06: ArtifactLeaseStore auto-creates missing cache/ subdir when parent profile exists
            string tmp = Path.Combine(Path.GetTempPath(), "ds-w6-reg-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string profDir = Path.Combine(tmp, "profile");
                Directory.CreateDirectory(profDir);
                string autoCache = Path.Combine(profDir, "cache");
                ArtifactLeaseStore leaseStore = new ArtifactLeaseStore(autoCache);
                LeaseEntry leaseEntry;
                string lCode, lErr;
                bool okLease = leaseStore.CreateLeasedArtifact(new byte[] { 1, 2, 3, 4 }, ".bin", "image", "application/octet-stream", 1, 1, "eccentric", 20, false, out leaseEntry, out lCode, out lErr);
                Check("W6-P1-06 ArtifactLeaseStore auto-creates missing <profile>/cache directory", okLease && Directory.Exists(autoCache) && leaseEntry != null, lErr);

                // P2-04: ProjectStore rev 1 undoStack[0].targetIds records actual added object ID, not _empty
                string srcPng = Path.Combine(tmp, "src.png");
                using (Bitmap b = new Bitmap(64, 64)) b.Save(srcPng, System.Drawing.Imaging.ImageFormat.Png);
                string projPath = Path.Combine(tmp, "proj.dsproj.json");
                ProjectManifest created;
                string pCode, pErr;
                ProjectStore.Create(tmp, projPath, srcPng, EditionKind.Basic, false, true, out created, out pCode, out pErr);
                JsonValue ops = StrictJson.Parse("[{\"op\":\"add\",\"object\":{\"id\":\"rect_actual_1\",\"kind\":\"rectangle\",\"geometry\":{\"x\":4,\"y\":4,\"width\":20,\"height\":20},\"style\":{\"color\":\"#FF3B30\",\"widthPx\":2}}}]");
                ProjectManifest updated;
                List<string> affected;
                bool replayed;
                bool appOk = ProjectStore.ApplyOperations(tmp, projPath, EditionKind.Basic, 0, "w6-req-1", ops, out updated, out affected, out replayed, out pCode, out pErr);
                JsonValue savedRoot = StrictJson.Parse(File.ReadAllText(projPath));
                JsonValue undo0 = savedRoot.Get("undoStack").ArrayValue[0];
                string firstTargetId = undo0.Get("targetIds").ArrayValue[0].StringValue;
                Check("W6-P2-04 ProjectStore rev 1 undoStack[0].targetIds records actual added ID instead of _empty", appOk && firstTargetId == "rect_actual_1", "firstTargetId=" + firstTargetId);
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        static int CountUnexpectedDiffsOutside(Bitmap src, Bitmap dst, Rectangle[] allowedRects)
        {
            int diffs = 0;
            for (int y = 0; y < src.Height; y++)
            {
                for (int x = 0; x < src.Width; x++)
                {
                    bool inside = false;
                    for (int i = 0; i < allowedRects.Length; i++)
                    {
                        if (allowedRects[i].Contains(x, y)) { inside = true; break; }
                    }
                    if (inside) continue;
                    if (src.GetPixel(x, y).ToArgb() != dst.GetPixel(x, y).ToArgb()) diffs++;
                }
            }
            return diffs;
        }

        static JsonValue RunCli(string exe, string[] args, out int exitCode)
        {
            ProcessStartInfo psi = new ProcessStartInfo();
            bool isWin = Environment.OSVersion.Platform == PlatformID.Win32NT;
            psi.FileName = isWin ? exe : "mono";
            psi.Arguments = isWin ? JoinArgs(args) : ("\"" + exe + "\" " + JoinArgs(args));
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = new System.Text.UTF8Encoding(false);
            psi.CreateNoWindow = true;
            using (Process p = Process.Start(psi))
            {
                string stdout = p.StandardOutput.ReadToEnd();
                p.WaitForExit(15000);
                exitCode = p.ExitCode;
                if (string.IsNullOrEmpty(stdout)) return null;
                return StrictJson.Parse(stdout.Trim());
            }
        }

        static string JoinArgs(string[] args)
        {
            string[] quoted = new string[args.Length];
            for (int i = 0; i < args.Length; i++)
                quoted[i] = "\"" + args[i].Replace("\"", "\\\"") + "\"";
            return string.Join(" ", quoted);
        }
    }
}
