using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public sealed class RecordingBudget
    {
        public int MaxDurationSeconds = 60;
        public int MaxFps = 30;
        public int MinFps = 1;
        public int MaxWidthPx = 1920;
        public int MaxHeightPx = 1080;
        public long MaxOutputBytes = 64L * 1024 * 1024;
        public int MaxFrames = 1800;
    }

    public sealed class MediaCapabilityProbe
    {
        public bool GifNativeAvailable = true;
        public bool MediaFoundationPresent;
        public bool VettedMediaPackAvailable;
        public string Mp4StatusReason;
        public bool AudioSupported = false; // Explicitly out of scope per spec §3.8 / §7

        public JsonValue ToJson()
        {
            JsonValue o = JsonValue.Object();
            o.Set("gifNativeAvailable", JsonValue.FromBool(GifNativeAvailable));
            o.Set("mediaFoundationPresent", JsonValue.FromBool(MediaFoundationPresent));
            o.Set("vettedMediaPackAvailable", JsonValue.FromBool(VettedMediaPackAvailable));
            o.Set("mp4Available", JsonValue.FromBool(MediaFoundationPresent || VettedMediaPackAvailable));
            o.Set("mp4StatusReason", JsonValue.FromString(Mp4StatusReason ?? ""));
            o.Set("audioSupported", JsonValue.FromBool(false));
            return o;
        }
    }

    /// <summary>
    /// Scoped click indicator event strictly inside the chosen visible recording region (REC-03).
    /// Intentionally contains ONLY region-local (x,y), timestamp, and button kind — ZERO keyboard input!
    /// </summary>
    public sealed class ScopedClickIndicator
    {
        public int LocalX;
        public int LocalY;
        public int FrameIndex;
        public Color RingColor = Color.FromArgb(220, 0xED, 0x1C, 0x24);
    }

    /// <summary>
    /// Live recording annotation with optional deterministic fade timing (P3-02).
    /// When Persistent is false, opacity decays linearly from StartFrame over FadeDurationFrames.
    /// </summary>
    public sealed class TimedLiveAnnotation
    {
        public AnnotationObject Object;
        public int StartFrame;
        public int FadeDurationFrames = 15;
        public bool Persistent = false;

        public double ComputeOpacityScale(int currentFrame)
        {
            if (Object == null) return 0.0;
            if (currentFrame < StartFrame) return 0.0;
            if (Persistent) return 1.0;
            int age = currentFrame - StartFrame;
            int dur = Math.Max(1, FadeDurationFrames);
            if (age >= dur) return 0.0;
            return 1.0 - ((double)age / dur);
        }
    }

    public sealed class RecordingMetrics
    {
        public int CapturedFrames;
        public int DroppedFrames;
        public long TotalDurationMs;
        public double TargetFps;
        public double EffectiveFps;
        public string StopReason;
        public bool Reencoded;
        public List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Offline selected-region GIF/MP4 encoding, live annotation/click-indicator compositing,
    /// head/tail trimming, spatial cropping, and MP4-to-GIF conversion (REC-01..REC-06, P3-02, P3-03, R-36).
    /// Zero audio, zero ambient recording, zero keylogging, strict finite budgets.
    /// </summary>
    public static class RecordingEngine
    {
        public static MediaCapabilityProbe ProbeCapabilities(string mediaPackDir)
        {
            MediaCapabilityProbe p = new MediaCapabilityProbe();
            p.GifNativeAvailable = true;
            p.AudioSupported = false;

            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                IntPtr mf = LoadLibrary("mfplat.dll");
                IntPtr rw = LoadLibrary("mfreadwrite.dll");
                if (mf != IntPtr.Zero && rw != IntPtr.Zero) p.MediaFoundationPresent = true;
                if (mf != IntPtr.Zero) FreeLibrary(mf);
                if (rw != IntPtr.Zero) FreeLibrary(rw);
            }

            if (!string.IsNullOrEmpty(mediaPackDir))
            {
                OfflinePackManifest pack;
                string code, err;
                if (OfflineProviderPack.TryLoadAndVerify(mediaPackDir, "media_mp4", out pack, out code, out err))
                    p.VettedMediaPackAvailable = true;
            }

            if (p.VettedMediaPackAvailable) p.Mp4StatusReason = "Vetted offline media_mp4 pack verified.";
            else if (p.MediaFoundationPresent) p.Mp4StatusReason = "Windows Media Foundation libraries present (verify H.264 codec availability at encode time; Windows N editions require Media Feature Pack or vetted offline pack).";
            else p.Mp4StatusReason = "MP4 encoding unavailable on this host without a vetted offline media_mp4 pack (built-in GIF89a remains available).";
            return p;
        }

        /// <summary>
        /// Composites optional region-scoped click indicators (REC-03) and live annotations (REC-04)
        /// onto a frame copy cleanly before encoding.
        /// </summary>
        public static Bitmap CompositeFrameOverlays(
            Bitmap rawFrame,
            int frameIndex,
            IList<ScopedClickIndicator> clicks,
            IList<AnnotationObject> liveAnnotations)
        {
            List<TimedLiveAnnotation> timed = null;
            if (liveAnnotations != null && liveAnnotations.Count > 0)
            {
                timed = new List<TimedLiveAnnotation>();
                for (int i = 0; i < liveAnnotations.Count; i++)
                {
                    TimedLiveAnnotation t = new TimedLiveAnnotation();
                    t.Object = liveAnnotations[i];
                    t.StartFrame = 0;
                    t.Persistent = true;
                    timed.Add(t);
                }
            }
            return CompositeFrameOverlaysTimed(rawFrame, frameIndex, clicks, timed);
        }

        /// <summary>
        /// Composites click indicators and timed (persistent or deterministically fading, P3-02) live annotations.
        /// </summary>
        public static Bitmap CompositeFrameOverlaysTimed(
            Bitmap rawFrame,
            int frameIndex,
            IList<ScopedClickIndicator> clicks,
            IList<TimedLiveAnnotation> timedAnnotations)
        {
            List<AnnotationObject> active = new List<AnnotationObject>();
            if (timedAnnotations != null)
            {
                for (int i = 0; i < timedAnnotations.Count; i++)
                {
                    TimedLiveAnnotation t = timedAnnotations[i];
                    if (t == null || t.Object == null) continue;
                    double scale = t.ComputeOpacityScale(frameIndex);
                    if (scale <= 0.02) continue;
                    AnnotationObject clone = t.Object.Clone();
                    double baseOp = clone.Opacity > 0 ? clone.Opacity : 1.0;
                    clone.Opacity = Math.Max(0.05, Math.Min(1.0, baseOp * scale));
                    Color c = Color.FromArgb(clone.ColorArgb);
                    int scaledA = (int)Math.Round((c.A > 0 ? c.A : 255) * scale);
                    clone.ColorArgb = Color.FromArgb(Math.Max(12, Math.Min(255, scaledA)), c.R, c.G, c.B).ToArgb();
                    active.Add(clone);
                }
            }

            Bitmap dst;
            if (active.Count > 0)
            {
                EccentricRenderResult rr = EccentricRenderer.Render(rawFrame, active);
                dst = rr.Image;
            }
            else
            {
                dst = new Bitmap(rawFrame.Width, rawFrame.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(dst))
                    g.DrawImage(rawFrame, 0, 0, rawFrame.Width, rawFrame.Height);
            }

            if (clicks != null && clicks.Count > 0)
            {
                using (Graphics g = Graphics.FromImage(dst))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    for (int i = 0; i < clicks.Count; i++)
                    {
                        ScopedClickIndicator c = clicks[i];
                        int age = frameIndex - c.FrameIndex;
                        if (age < 0 || age > 4) continue;
                        if (c.LocalX < 0 || c.LocalY < 0 || c.LocalX >= dst.Width || c.LocalY >= dst.Height) continue;
                        int radius = 10 + age * 5;
                        int alpha = Math.Max(40, 220 - age * 45);
                        using (Pen pen = new Pen(Color.FromArgb(alpha, c.RingColor.R, c.RingColor.G, c.RingColor.B), 3f))
                            g.DrawEllipse(pen, c.LocalX - radius, c.LocalY - radius, radius * 2, radius * 2);
                    }
                }
            }
            return dst;
        }

        public static bool TryEncodeGif(
            IList<AnimatedFrame> frames,
            string outputPath,
            bool allowOverwrite,
            RecordingBudget budget,
            out ArtifactReceipt receipt,
            out RecordingMetrics metrics,
            out string code,
            out string error)
        {
            receipt = null;
            metrics = new RecordingMetrics();
            if (budget == null) budget = new RecordingBudget();

            if (frames == null || frames.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "No frames provided for GIF encoding.";
                return false;
            }
            if (frames.Count > budget.MaxFrames)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Frame count exceeds maxFrames (" + budget.MaxFrames + ").";
                return false;
            }

            int w = frames[0].Image.Width;
            int h = frames[0].Image.Height;
            if (w > budget.MaxWidthPx || h > budget.MaxHeightPx)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Recording dimensions " + w + "x" + h + " exceed budget " + budget.MaxWidthPx + "x" + budget.MaxHeightPx + ".";
                return false;
            }

            long totalMs = 0;
            for (int i = 0; i < frames.Count; i++) totalMs += Math.Max(20, frames[i].DelayMs);
            if (totalMs > (long)budget.MaxDurationSeconds * 1000L)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Recording duration (" + totalMs + " ms) exceeds budget (" + budget.MaxDurationSeconds + " s).";
                return false;
            }

            byte[] gifBytes = Gif89aCodec.Encode(frames, true);
            if (gifBytes.Length > budget.MaxOutputBytes)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Encoded GIF (" + gifBytes.Length + " bytes) exceeds budget (" + budget.MaxOutputBytes + " bytes).";
                return false;
            }

            string writeErr;
            if (!PathSafety.AtomicWriteBytes(outputPath, gifBytes, allowOverwrite, out writeErr))
            {
                code = ErrorCodes.IO_ERROR;
                error = writeErr;
                return false;
            }

            metrics.CapturedFrames = frames.Count;
            metrics.TotalDurationMs = totalMs;
            metrics.EffectiveFps = totalMs > 0 ? Math.Round(frames.Count * 1000.0 / totalMs, 2) : 0;
            metrics.StopReason = "completed";
            metrics.Reencoded = true;

            receipt = new ArtifactReceipt();
            receipt.ArtifactId = "rec_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            receipt.Kind = "recording_gif";
            receipt.MimeType = "image/gif";
            receipt.Path = outputPath;
            receipt.WidthPx = w;
            receipt.HeightPx = h;
            receipt.Bytes = gifBytes.Length;
            receipt.Sha256 = CryptoHash.Sha256Hex(gifBytes);
            receipt.Ownership = "user_export";
            receipt.DisclosureMode = "metadata_ref";

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static bool TryEncodeMp4FromFrameFiles(
            IList<string> framePngPaths,
            int fps,
            string mediaPackDir,
            string outputPath,
            bool allowOverwrite,
            RecordingBudget budget,
            out ArtifactReceipt receipt,
            out RecordingMetrics metrics,
            out string code,
            out string error)
        {
            receipt = null;
            metrics = new RecordingMetrics();
            if (budget == null) budget = new RecordingBudget();

            if (fps < budget.MinFps || fps > budget.MaxFps)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "FPS must be between " + budget.MinFps + " and " + budget.MaxFps + ".";
                return false;
            }
            if (framePngPaths == null || framePngPaths.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "No input frame files provided.";
                return false;
            }

            if (string.IsNullOrEmpty(mediaPackDir) && Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                if (MediaFoundationMp4Encoder.TryEncodeFromFrameFiles(
                    framePngPaths, fps, outputPath, allowOverwrite, budget,
                    out receipt, out metrics, out code, out error))
                {
                    return true;
                }
                // On Windows N editions or hosts missing H.264 MFT, return honest UNAVAILABLE_ON_THIS_HOST
                return false;
            }

            OfflinePackManifest pack;
            if (!OfflineProviderPack.TryLoadAndVerify(mediaPackDir, "media_mp4", out pack, out code, out error))
                return false;

            if (File.Exists(outputPath) && !allowOverwrite)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Output MP4 already exists and overwrite is disabled.";
                return false;
            }

            // Stage sequential frame links/copies into a private temp directory so ffmpeg reads strictly approved frames only
            string stageDir = Path.Combine(Path.GetTempPath(), "ds-mp4-stage-" + Guid.NewGuid().ToString("N"));
            string tempOut = outputPath + ".ds_tmp_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp4";
            Directory.CreateDirectory(stageDir);
            try
            {
                int w = 0, h = 0;
                for (int i = 0; i < framePngPaths.Count; i++)
                {
                    ImageHeaderInfo hdr;
                    string hCode, hErr;
                    if (!ImageFileCodec.TryInspectHeader(framePngPaths[i], out hdr, out hCode, out hErr))
                    {
                        code = hCode; error = hErr; return false;
                    }
                    if (i == 0) { w = hdr.WidthPx; h = hdr.HeightPx; }
                    if (hdr.WidthPx > budget.MaxWidthPx || hdr.HeightPx > budget.MaxHeightPx)
                    {
                        code = ErrorCodes.LIMIT_EXCEEDED;
                        error = "Frame dimensions exceed recording budget.";
                        return false;
                    }
                    File.Copy(framePngPaths[i], Path.Combine(stageDir, string.Format(CultureInfo.InvariantCulture, "frame_{0:00000}.png", i + 1)));
                }

                // Pad odd dimensions cleanly to even for H.264 yuv420p compatibility (per §3.8!)
                string vf = "pad=ceil(iw/2)*2:ceil(ih/2)*2";
                string pattern = Path.Combine(stageDir, "frame_%05d.png");
                string args = "-y -nostdin -loglevel error -framerate " + fps + " -i \"" + pattern + "\" -vf \"" + vf
                    + "\" -c:v libx264 -pix_fmt yuv420p -movflags +faststart -an \"" + tempOut + "\"";

                WorkerExecResult exec = OfflineProviderPack.RunBoundedWorker(pack, args, 30000);
                if (!exec.Ok || !File.Exists(tempOut))
                {
                    code = exec.Code == ErrorCodes.OK ? ErrorCodes.INTERNAL_ERROR : exec.Code;
                    error = "MP4 encoding failed: " + (string.IsNullOrEmpty(exec.Stderr) ? exec.Error : exec.Stderr.Trim());
                    return false;
                }

                byte[] mp4Bytes = File.ReadAllBytes(tempOut);
                if (mp4Bytes.Length > budget.MaxOutputBytes)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = "Encoded MP4 exceeds max output size budget.";
                    return false;
                }

                string wErr;
                if (!PathSafety.AtomicWriteBytes(outputPath, mp4Bytes, allowOverwrite, out wErr))
                {
                    code = ErrorCodes.IO_ERROR; error = wErr; return false;
                }

                metrics.CapturedFrames = framePngPaths.Count;
                metrics.TargetFps = fps;
                metrics.EffectiveFps = fps;
                metrics.TotalDurationMs = (long)Math.Round(framePngPaths.Count * 1000.0 / fps);
                metrics.StopReason = "completed";
                metrics.Reencoded = true;

                receipt = new ArtifactReceipt();
                receipt.ArtifactId = "mp4_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                receipt.Kind = "recording_mp4";
                receipt.MimeType = "video/mp4";
                receipt.Path = outputPath;
                receipt.WidthPx = (w % 2 == 0) ? w : w + 1;
                receipt.HeightPx = (h % 2 == 0) ? h : h + 1;
                receipt.Bytes = mp4Bytes.Length;
                receipt.Sha256 = CryptoHash.Sha256Hex(mp4Bytes);
                receipt.Ownership = "user_export";
                receipt.DisclosureMode = "metadata_ref";
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
            finally
            {
                try { if (File.Exists(tempOut)) File.Delete(tempOut); } catch { }
                try { if (Directory.Exists(stageDir)) Directory.Delete(stageDir, true); } catch { }
            }
        }

        /// <summary>Head/tail trim for GIF (built-in frame-accurate re-encode) or MP4 (via vetted media_mp4 pack, REC-05).</summary>
        public static bool TryTrimMedia(
            string inputPath,
            int startMs,
            int endMs,
            string mediaPackDir,
            string outputPath,
            bool allowOverwrite,
            out ArtifactReceipt receipt,
            out RecordingMetrics metrics,
            out string code,
            out string error)
        {
            receipt = null;
            metrics = new RecordingMetrics();
            if (startMs < 0 || endMs <= startMs)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Invalid trim interval: require 0 <= startMs < endMs.";
                return false;
            }

            string ext = Path.GetExtension(inputPath).ToLowerInvariant();
            if (ext == ".gif")
            {
                List<AnimatedFrame> frames = Gif89aCodec.DecodeFrames(inputPath, 1800);
                List<AnimatedFrame> kept = new List<AnimatedFrame>();
                try
                {
                    int cursor = 0;
                    for (int i = 0; i < frames.Count; i++)
                    {
                        int next = cursor + frames[i].DelayMs;
                        if (next > startMs && cursor < endMs)
                        {
                            kept.Add(frames[i]);
                            frames[i] = null; // transfer ownership
                        }
                        cursor = next;
                    }
                    if (kept.Count == 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "Trim interval [" + startMs + ", " + endMs + "] ms selects zero GIF frames.";
                        return false;
                    }
                    bool ok = TryEncodeGif(kept, outputPath, allowOverwrite, new RecordingBudget(), out receipt, out metrics, out code, out error);
                    if (ok) metrics.Warnings.Add("GIF trim re-encodes selected frame interval (frame-accurate; not claimed lossless).");
                    return ok;
                }
                finally
                {
                    for (int i = 0; i < frames.Count; i++) if (frames[i] != null) frames[i].Dispose();
                    for (int i = 0; i < kept.Count; i++) if (kept[i] != null) kept[i].Dispose();
                }
            }
            else if (ext == ".mp4")
            {
                OfflinePackManifest pack;
                if (!OfflineProviderPack.TryLoadAndVerify(mediaPackDir, "media_mp4", out pack, out code, out error))
                    return false;
                if (File.Exists(outputPath) && !allowOverwrite)
                {
                    code = ErrorCodes.IO_ERROR;
                    error = "Output file exists and overwrite is disabled.";
                    return false;
                }

                string tempOut = outputPath + ".ds_trim_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp4";
                try
                {
                    double ss = startMs / 1000.0;
                    double dur = (endMs - startMs) / 1000.0;
                    string args = string.Format(CultureInfo.InvariantCulture,
                        "-y -nostdin -loglevel error -ss {0:0.###} -t {1:0.###} -i \"{2}\" -c:v libx264 -pix_fmt yuv420p -movflags +faststart -an \"{3}\"",
                        ss, dur, inputPath, tempOut);
                    WorkerExecResult exec = OfflineProviderPack.RunBoundedWorker(pack, args, 30000);
                    if (!exec.Ok || !File.Exists(tempOut))
                    {
                        code = exec.Code == ErrorCodes.OK ? ErrorCodes.INTERNAL_ERROR : exec.Code;
                        error = "MP4 trim failed: " + (string.IsNullOrEmpty(exec.Stderr) ? exec.Error : exec.Stderr.Trim());
                        return false;
                    }
                    byte[] bytes = File.ReadAllBytes(tempOut);
                    string wErr;
                    if (!PathSafety.AtomicWriteBytes(outputPath, bytes, allowOverwrite, out wErr))
                    {
                        code = ErrorCodes.IO_ERROR; error = wErr; return false;
                    }
                    metrics.TotalDurationMs = endMs - startMs;
                    metrics.Reencoded = true;
                    metrics.StopReason = "completed";
                    metrics.Warnings.Add("MP4 trim re-encodes selected interval for accurate endpoints (not claimed lossless).");

                    receipt = new ArtifactReceipt();
                    receipt.ArtifactId = "trim_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                    receipt.Kind = "recording_mp4";
                    receipt.MimeType = "video/mp4";
                    receipt.Path = outputPath;
                    receipt.Bytes = bytes.Length;
                    receipt.Sha256 = CryptoHash.Sha256Hex(bytes);
                    receipt.Ownership = "user_export";
                    receipt.DisclosureMode = "metadata_ref";
                    code = ErrorCodes.OK;
                    error = null;
                    return true;
                }
                finally
                {
                    try { if (File.Exists(tempOut)) File.Delete(tempOut); } catch { }
                }
            }

            code = ErrorCodes.UNSUPPORTED_FEATURE;
            error = "Unsupported trim input format '" + ext + "' (supported: .gif, .mp4).";
            return false;
        }

        /// <summary>Local bounded MP4-to-GIF conversion (REC-06) using vetted offline media_mp4 pack.</summary>
        public static bool TryConvertMp4ToGif(
            string mp4Path,
            string mediaPackDir,
            string outputGifPath,
            int fps,
            int maxWidthPx,
            int maxDurationSeconds,
            bool allowOverwrite,
            out ArtifactReceipt receipt,
            out RecordingMetrics metrics,
            out string code,
            out string error)
        {
            receipt = null;
            metrics = new RecordingMetrics();
            if (fps < 1 || fps > 30) fps = 10;
            if (maxWidthPx < 32 || maxWidthPx > 1920) maxWidthPx = 800;
            if (maxDurationSeconds < 1 || maxDurationSeconds > 60) maxDurationSeconds = 30;

            OfflinePackManifest pack;
            if (!OfflineProviderPack.TryLoadAndVerify(mediaPackDir, "media_mp4", out pack, out code, out error))
                return false;

            if (File.Exists(outputGifPath) && !allowOverwrite)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Output GIF exists and overwrite is disabled.";
                return false;
            }

            string tempGif = outputGifPath + ".ds_conv_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".gif";
            try
            {
                string filter = string.Format(CultureInfo.InvariantCulture,
                    "fps={0},scale='min({1},iw)':-1:flags=lanczos,split[s0][s1];[s0]palettegen[p];[s1][p]paletteuse",
                    fps, maxWidthPx);
                string args = string.Format(CultureInfo.InvariantCulture,
                    "-y -nostdin -loglevel error -t {0} -i \"{1}\" -vf \"{2}\" -loop 0 \"{3}\"",
                    maxDurationSeconds, mp4Path, filter, tempGif);
                WorkerExecResult exec = OfflineProviderPack.RunBoundedWorker(pack, args, 45000);
                if (!exec.Ok || !File.Exists(tempGif))
                {
                    code = exec.Code == ErrorCodes.OK ? ErrorCodes.INTERNAL_ERROR : exec.Code;
                    error = "MP4-to-GIF conversion failed: " + (string.IsNullOrEmpty(exec.Stderr) ? exec.Error : exec.Stderr.Trim());
                    return false;
                }

                byte[] bytes = File.ReadAllBytes(tempGif);
                if (bytes.Length > 64L * 1024 * 1024)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = "Converted GIF exceeds 64 MiB budget.";
                    return false;
                }
                string wErr;
                if (!PathSafety.AtomicWriteBytes(outputGifPath, bytes, allowOverwrite, out wErr))
                {
                    code = ErrorCodes.IO_ERROR; error = wErr; return false;
                }

                ImageHeaderInfo hdr;
                string hc, he;
                ImageFileCodec.TryInspectHeader(outputGifPath, out hdr, out hc, out he);

                int gifFrames;
                int gifDurationMs;
                InspectGifFrameMetrics(bytes, fps, out gifFrames, out gifDurationMs);
                metrics.CapturedFrames = gifFrames;
                metrics.TotalDurationMs = gifDurationMs;
                metrics.TargetFps = fps;
                metrics.EffectiveFps = gifDurationMs > 0 && gifFrames > 0
                    ? Math.Round((gifFrames * 1000.0) / gifDurationMs, 2)
                    : fps;
                metrics.Reencoded = true;
                metrics.StopReason = "completed";

                receipt = new ArtifactReceipt();
                receipt.ArtifactId = "gif_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                receipt.Kind = "recording_gif";
                receipt.MimeType = "image/gif";
                receipt.Path = outputGifPath;
                receipt.WidthPx = hdr != null ? hdr.WidthPx : 0;
                receipt.HeightPx = hdr != null ? hdr.HeightPx : 0;
                receipt.Bytes = bytes.Length;
                receipt.Sha256 = CryptoHash.Sha256Hex(bytes);
                receipt.Ownership = "user_export";
                receipt.DisclosureMode = "metadata_ref";
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
            finally
            {
                try { if (File.Exists(tempGif)) File.Delete(tempGif); } catch { }
            }
        }

        /// <summary>
        /// Post-record spatial crop (P3-03): crops recorded GIF (pure MIT) or MP4 (vetted media_mp4 pack)
        /// strictly to an explicit integer rectangle inside source dimensions, preserving the original file.
        /// </summary>
        public static bool TryCropMedia(
            string inputPath,
            IntRect cropRect,
            string mediaPackDir,
            string outputPath,
            bool allowOverwrite,
            out ArtifactReceipt receipt,
            out RecordingMetrics metrics,
            out string code,
            out string error)
        {
            receipt = null;
            metrics = new RecordingMetrics();
            if (cropRect.IsEmpty || cropRect.Width < 16 || cropRect.Height < 16 || cropRect.X < 0 || cropRect.Y < 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Crop rectangle must have non-negative origin and dimensions >= 16x16 px.";
                return false;
            }
            if (File.Exists(outputPath) && !allowOverwrite)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Output file already exists and overwrite is disabled (original preserved).";
                return false;
            }

            string ext = Path.GetExtension(inputPath).ToLowerInvariant();
            if (ext == ".gif")
            {
                List<AnimatedFrame> frames = Gif89aCodec.DecodeFrames(inputPath, 1800);
                List<AnimatedFrame> cropped = new List<AnimatedFrame>();
                try
                {
                    if (frames.Count == 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "Input GIF contains zero decodable frames.";
                        return false;
                    }
                    int srcW = frames[0].Image.Width;
                    int srcH = frames[0].Image.Height;
                    IntRect srcBounds = new IntRect(0, 0, srcW, srcH);
                    if (!srcBounds.ContainsRect(cropRect))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "Crop rectangle exceeds GIF dimensions " + srcW + "x" + srcH + " (no silent clamping).";
                        return false;
                    }
                    for (int i = 0; i < frames.Count; i++)
                    {
                        Bitmap dst = new Bitmap(cropRect.Width, cropRect.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                        using (Graphics g = Graphics.FromImage(dst))
                        {
                            g.DrawImage(frames[i].Image,
                                new Rectangle(0, 0, cropRect.Width, cropRect.Height),
                                new Rectangle(cropRect.X, cropRect.Y, cropRect.Width, cropRect.Height),
                                GraphicsUnit.Pixel);
                        }
                        AnimatedFrame cf = new AnimatedFrame();
                        cf.Image = dst;
                        cf.DelayMs = frames[i].DelayMs;
                        cropped.Add(cf);
                    }
                    bool ok = TryEncodeGif(cropped, outputPath, allowOverwrite, new RecordingBudget(), out receipt, out metrics, out code, out error);
                    if (ok) metrics.Warnings.Add("Spatial crop re-encodes GIF into a separate derivative; original preserved.");
                    return ok;
                }
                finally
                {
                    for (int i = 0; i < frames.Count; i++) if (frames[i] != null) frames[i].Dispose();
                    for (int i = 0; i < cropped.Count; i++) if (cropped[i] != null) cropped[i].Dispose();
                }
            }
            else if (ext == ".mp4")
            {
                OfflinePackManifest pack;
                if (!OfflineProviderPack.TryLoadAndVerify(mediaPackDir, "media_mp4", out pack, out code, out error))
                    return false;
                string tempOut = outputPath + ".ds_crop_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".mp4";
                try
                {
                    string vf = string.Format(CultureInfo.InvariantCulture,
                        "crop={0}:{1}:{2}:{3},pad=ceil(iw/2)*2:ceil(ih/2)*2",
                        cropRect.Width, cropRect.Height, cropRect.X, cropRect.Y);
                    string args = string.Format(CultureInfo.InvariantCulture,
                        "-y -nostdin -loglevel error -i \"{0}\" -vf \"{1}\" -c:v libx264 -pix_fmt yuv420p -movflags +faststart -an \"{2}\"",
                        inputPath, vf, tempOut);
                    WorkerExecResult exec = OfflineProviderPack.RunBoundedWorker(pack, args, 30000);
                    if (!exec.Ok || !File.Exists(tempOut))
                    {
                        code = exec.Code == ErrorCodes.OK ? ErrorCodes.INTERNAL_ERROR : exec.Code;
                        error = "MP4 spatial crop failed: " + (string.IsNullOrEmpty(exec.Stderr) ? exec.Error : exec.Stderr.Trim());
                        return false;
                    }
                    byte[] bytes = File.ReadAllBytes(tempOut);
                    string wErr;
                    if (!PathSafety.AtomicWriteBytes(outputPath, bytes, allowOverwrite, out wErr))
                    {
                        code = ErrorCodes.IO_ERROR; error = wErr; return false;
                    }
                    metrics.Reencoded = true;
                    metrics.StopReason = "completed";
                    metrics.Warnings.Add("MP4 spatial crop re-encodes into a separate derivative; original preserved.");

                    receipt = new ArtifactReceipt();
                    receipt.ArtifactId = "crop_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                    receipt.Kind = "recording_mp4";
                    receipt.MimeType = "video/mp4";
                    receipt.Path = outputPath;
                    receipt.WidthPx = (cropRect.Width % 2 == 0) ? cropRect.Width : cropRect.Width + 1;
                    receipt.HeightPx = (cropRect.Height % 2 == 0) ? cropRect.Height : cropRect.Height + 1;
                    receipt.Bytes = bytes.Length;
                    receipt.Sha256 = CryptoHash.Sha256Hex(bytes);
                    receipt.Ownership = "user_export";
                    receipt.DisclosureMode = "metadata_ref";
                    code = ErrorCodes.OK;
                    error = null;
                    return true;
                }
                finally
                {
                    try { if (File.Exists(tempOut)) File.Delete(tempOut); } catch { }
                }
            }

            code = ErrorCodes.UNSUPPORTED_FEATURE;
            error = "Unsupported crop input format '" + ext + "' (supported: .gif, .mp4).";
            return false;
        }

        private static void InspectGifFrameMetrics(byte[] gifBytes, int fallbackFps, out int frameCount, out int totalDurationMs)
        {
            frameCount = 0;
            totalDurationMs = 0;
            if (gifBytes == null || gifBytes.Length < 14)
            {
                return;
            }

            int pos = 13;
            byte packed = gifBytes[10];
            if ((packed & 0x80) != 0)
            {
                int gctEntries = 1 << ((packed & 0x07) + 1);
                pos += gctEntries * 3;
            }

            int defaultDelayMs = fallbackFps > 0 ? Math.Max(20, (int)Math.Round(1000.0 / fallbackFps)) : 100;
            int pendingDelayMs = defaultDelayMs;

            while (pos < gifBytes.Length)
            {
                byte marker = gifBytes[pos++];
                if (marker == 0x3B)
                {
                    break;
                }
                else if (marker == 0x21)
                {
                    if (pos >= gifBytes.Length) break;
                    byte label = gifBytes[pos++];
                    if (label == 0xF9 && pos + 5 <= gifBytes.Length)
                    {
                        byte blockSize = gifBytes[pos++];
                        if (blockSize >= 4 && pos + blockSize <= gifBytes.Length)
                        {
                            int delayCs = gifBytes[pos + 1] | (gifBytes[pos + 2] << 8);
                            pendingDelayMs = delayCs > 0 ? delayCs * 10 : defaultDelayMs;
                        }
                        pos += blockSize;
                        while (pos < gifBytes.Length)
                        {
                            int subLen = gifBytes[pos++];
                            if (subLen == 0) break;
                            pos += subLen;
                        }
                    }
                    else
                    {
                        while (pos < gifBytes.Length)
                        {
                            int subLen = gifBytes[pos++];
                            if (subLen == 0) break;
                            pos += subLen;
                        }
                    }
                }
                else if (marker == 0x2C)
                {
                    if (pos + 9 > gifBytes.Length) break;
                    byte imgPacked = gifBytes[pos + 8];
                    pos += 9;
                    if ((imgPacked & 0x80) != 0)
                    {
                        int lctEntries = 1 << ((imgPacked & 0x07) + 1);
                        pos += lctEntries * 3;
                    }
                    if (pos >= gifBytes.Length) break;
                    pos++; // LZW minimum code size
                    while (pos < gifBytes.Length)
                    {
                        int subLen = gifBytes[pos++];
                        if (subLen == 0) break;
                        pos += subLen;
                    }
                    frameCount++;
                    totalDurationMs += pendingDelayMs > 0 ? pendingDelayMs : defaultDelayMs;
                    pendingDelayMs = defaultDelayMs;
                }
                else
                {
                    break;
                }
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr LoadLibrary(string name);
        [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr hModule);
    }
}
