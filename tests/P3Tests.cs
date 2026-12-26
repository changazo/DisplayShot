using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.Tests
{
    internal static class P3Tests
    {
        static int passed = 0;
        static int failed = 0;

        static void Check(string name, bool cond, string detail)
        {
            if (cond)
            {
                passed++;
                Console.WriteLine("PASS: " + name);
            }
            else
            {
                failed++;
                Console.WriteLine("FAIL: " + name + " -- " + detail);
            }
        }

        public static int Main(string[] args)
        {
            TestP302FadingLiveInk();
            TestP304AppearanceThemes();
            TestP306LivePointingEngine();
            TestPhase2NativeFallbacks();

            Console.WriteLine("P3 Unit Summary: " + passed + " passed, " + failed + " failed");
            return failed == 0 ? 0 : 1;
        }

        static void TestP302FadingLiveInk()
        {
            using (Bitmap bg = new Bitmap(120, 80))
            {
                using (Graphics g = Graphics.FromImage(bg)) g.Clear(Color.White);

                AnnotationObject mark = new AnnotationObject();
                mark.Id = "fade_1";
                mark.Kind = AnnotationKind.Rectangle;
                mark.X = 20; mark.Y = 20; mark.Width = 60; mark.Height = 40;
                mark.ColorArgb = Color.FromArgb(255, 220, 30, 30).ToArgb();
                mark.ColorHex = "#DC1E1E";
                mark.WidthPx = 4;

                TimedLiveAnnotation t = new TimedLiveAnnotation();
                t.Object = mark;
                t.StartFrame = 2;
                t.FadeDurationFrames = 10;
                t.Persistent = false;

                Check("P3-02-01 opacity is 0 before startFrame", t.ComputeOpacityScale(1) == 0.0, t.ComputeOpacityScale(1).ToString());
                Check("P3-02-02 opacity is 1.0 at startFrame", Math.Abs(t.ComputeOpacityScale(2) - 1.0) < 1e-6, t.ComputeOpacityScale(2).ToString());
                Check("P3-02-03 opacity decays linearly to 0.5 at midpoint", Math.Abs(t.ComputeOpacityScale(7) - 0.5) < 1e-6, t.ComputeOpacityScale(7).ToString());
                Check("P3-02-04 opacity reaches 0.0 after fadeDurationFrames", t.ComputeOpacityScale(12) == 0.0, t.ComputeOpacityScale(12).ToString());

                List<TimedLiveAnnotation> list = new List<TimedLiveAnnotation> { t };
                using (Bitmap f2 = RecordingEngine.CompositeFrameOverlaysTimed(bg, 2, null, list))
                using (Bitmap f12 = RecordingEngine.CompositeFrameOverlaysTimed(bg, 12, null, list))
                {
                    Color cActive = f2.GetPixel(20, 20);
                    Color cFaded = f12.GetPixel(20, 20);
                    Check("P3-02-05 fading ink draws visibly on frame 2", cActive.R > 180 && cActive.G < 100, cActive.ToString());
                    Check("P3-02-06 fading ink completely disappears by frame 12", cFaded.R == 255 && cFaded.G == 255 && cFaded.B == 255, cFaded.ToString());
                }

                t.Persistent = true;
                Check("P3-02-07 persistent toggle keeps opacity 1.0 indefinitely", Math.Abs(t.ComputeOpacityScale(999) - 1.0) < 1e-6, t.ComputeOpacityScale(999).ToString());
            }
        }

        static void TestP304AppearanceThemes()
        {
            EccentricPalette dark = EccentricPalette.ForMode(EccentricThemeMode.Dark);
            EccentricPalette light = EccentricPalette.ForMode(EccentricThemeMode.Light);
            EccentricPalette sys = EccentricPalette.ForMode(EccentricThemeMode.System);

            Check("P3-04-01 dark palette aligns with canonical changazo/page charcoal background",
                dark.Background == Color.FromArgb(0x2A, 0x31, 0x3F) && dark.Lavender == Color.FromArgb(0xED, 0xE5, 0xFF),
                dark.Background.ToString());
            Check("P3-04-02 light palette has light background and dark foreground", light.Background.R > 235 && light.Lavender.R < 50, light.Background.ToString());
            Check("P3-04-03 canonical grape accent #6B4E71 preserved across themes",
                dark.Grape == Color.FromArgb(0x6B, 0x4E, 0x71) && dark.Grape == light.Grape,
                dark.Grape + " vs " + light.Grape);
            Check("P3-04-04 system theme resolves deterministically without crashing", sys.ResolvedMode == EccentricThemeMode.Dark || sys.ResolvedMode == EccentricThemeMode.Light, sys.ResolvedMode.ToString());

            string tmpDir = Path.Combine(Path.GetTempPath(), "ds-p304-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                EccentricSettings s = new EccentricSettings(tmpDir);
                s.AppearanceTheme = "light";
                string err;
                bool saved = s.TrySave(out err);
                EccentricSettings s2 = new EccentricSettings(tmpDir);
                Check("P3-04-05 AppearanceTheme persists cleanly in DisplayShot.Eccentric.ini", saved && s2.AppearanceTheme == "light", s2.AppearanceTheme);
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }

        static void TestP306LivePointingEngine()
        {
            LivePointingEngine eng = new LivePointingEngine();
            DateTime t0 = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
            IntRect[] topo = new[] { new IntRect(0, 0, 1920, 1080) };
            IntRect anchor = new IntRect(100, 100, 800, 600);

            // Recovery-route guard for click-through
            eng.SetRecoveryRouteAvailable(false);
            LivePointingSession sess;
            string code, err;
            bool startedNoRec = eng.StartUserSession("s1", anchor, 12345L, topo, true, 10, t0, out sess, out code, out err);
            Check("P3-06-01 click-through pointing refused without recovery route", !startedNoRec, code + ":" + err);

            eng.SetRecoveryRouteAvailable(true);
            bool started = eng.StartUserSession("s1", anchor, 12345L, topo, true, 10, t0, out sess, out code, out err);
            Check("P3-06-02 user-started pointing session succeeds at frameRevision 1", started && sess.FrameRevision == 1 && sess.State == PointingVisibilityState.Active, code + ":" + err);

            TransientPointingMark mark;
            bool oob = eng.AddTransientMark(sess.PointingSessionId, 1, "callout_box", new IntRect(750, 550, 100, 100), "OOB", "#E09FC6", 15, t0, out mark, out code, out err);
            Check("P3-06-03 out-of-bounds pointing mark rejected without clamping", !oob && code == ErrorCodes.INVALID_ARGUMENT, code);

            bool okMark = eng.AddTransientMark(sess.PointingSessionId, 1, "callout_box", new IntRect(50, 50, 120, 40), "Eq. 2", "#E09FC6", 15, t0, out mark, out code, out err);
            Check("P3-06-04 valid transient mark added inside anchored frame", okMark && mark.FrameRevision == 1, code + ":" + err);

            // R-38 Stale-coordinate auto-hide on foreground focus change
            LivePointingSession afterFocus = eng.EvaluateEnvironment(99999L, anchor, topo, t0.AddSeconds(2));
            Check("P3-06-05 foreground change immediately hides marks as HiddenStale", afterFocus.State == PointingVisibilityState.HiddenStale && afterFocus.Marks.Count == 0, afterFocus.State.ToString());

            bool staleMark = eng.AddTransientMark(sess.PointingSessionId, 1, "pulse_ring", new IntRect(40, 40, 40, 40), "Stale", "#E09FC6", 15, t0.AddSeconds(3), out mark, out code, out err);
            Check("P3-06-06 adding mark while stale rejected with REVISION_CONFLICT", !staleMark && code == ErrorCodes.REVISION_CONFLICT, code + ":" + err);

            // Explicit user refresh increments FrameRevision to 2 and clears old marks
            LivePointingSession refreshed;
            bool refOk = eng.RefreshByUser(sess.PointingSessionId, new IntRect(120, 120, 800, 600), 12345L, topo, t0.AddSeconds(4), out refreshed, out code, out err);
            Check("P3-06-07 user refresh re-anchors at frameRevision 2 with 0 stale marks", refOk && refreshed.FrameRevision == 2 && refreshed.Marks.Count == 0, code + ":" + err);

            bool oldRevMark = eng.AddTransientMark(sess.PointingSessionId, 1, "callout_box", new IntRect(40, 40, 40, 40), "OldRev", "#E09FC6", 15, t0.AddSeconds(5), out mark, out code, out err);
            Check("P3-06-08 mark referencing stale frameRevision 1 rejected", !oldRevMark && code == ErrorCodes.REVISION_CONFLICT, code);

            bool newRevMark = eng.AddTransientMark(sess.PointingSessionId, 2, "pulse_ring", new IntRect(40, 40, 40, 40), "Rev2", "#E09FC6", 10, t0.AddSeconds(5), out mark, out code, out err);
            Check("P3-06-09 mark referencing verified frameRevision 2 accepted", newRevMark, code + ":" + err);

            // TTL auto-prunes expired mark
            LivePointingSession afterTtl = eng.GetSnapshot(t0.AddSeconds(16));
            Check("P3-06-10 short-lived transient mark expires automatically after TTL", afterTtl.Marks.Count == 0 && afterTtl.State == PointingVisibilityState.Active, "count=" + afterTtl.Marks.Count);

            // Recovery route loss auto-disables click-through & hides overlay
            eng.SetRecoveryRouteAvailable(false);
            LivePointingSession afterLoss = eng.GetSnapshot(t0.AddSeconds(17));
            Check("P3-06-11 recovery route loss auto-disables click-through and hides", !afterLoss.ClickThrough && afterLoss.State == PointingVisibilityState.HiddenStale, afterLoss.State.ToString());

            bool ended = eng.EndSession(sess.PointingSessionId, out code, out err);
            Check("P3-06-12 EndSession cleanly terminates pointing session", ended, code);
        }

        static void TestPhase2NativeFallbacks()
        {
            // Verify WGC and MediaFoundation fail closed cleanly on Linux without crashing!
            using (IsolatedCaptureResult wgc = IsolatedWindowCapture.TryCaptureWindowIsolated(new IntPtr(1), 0, false, 0, 0, 100))
            {
                Check("PH2-WGC-01 WGC single-frame fails closed honestly on Linux", !wgc.Ok && !wgc.TrulyIsolated && wgc.Code == ErrorCodes.UNSUPPORTED_FEATURE, wgc.Code + ":" + wgc.Message);
            }
            ArtifactReceipt rec;
            RecordingMetrics met;
            string code, err;
            bool isWin = Environment.OSVersion.Platform == PlatformID.Win32NT;
            bool mf = MediaFoundationMp4Encoder.TryEncodeFromFrameFiles(new string[0], 10, Path.Combine(Path.GetTempPath(), "none.mp4"), true, null, out rec, out met, out code, out err);
            Check("PH2-MF-01 MediaFoundation MP4 fails closed honestly", !mf && (isWin ? (code == ErrorCodes.INVALID_ARGUMENT || code == ErrorCodes.UNSUPPORTED_FEATURE) : code == ErrorCodes.UNSUPPORTED_FEATURE), code + ":" + err);
        }
    }
}
