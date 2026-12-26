using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.EccentricCli
{
    internal static partial class EccentricCliProgram
    {
        static void RegisterM7Commands(Dictionary<string, CommandSpec> reg)
        {
            Register(reg, "recording.request", CapabilityStates.Available, null, false, false, ModesStatelessOrLive, HandoffExport, HandleRecordingRequest);
            Register(reg, "recording.status", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandleRecordingStatus);
            Register(reg, "recording.stop", CapabilityStates.Available, null, true, false, ModesLive, HandoffMeta, HandleRecordingStop);
            Register(reg, "recording.trim", CapabilityStates.Available, null, false, false, ModesStateless, HandoffExport, HandleRecordingTrim);
            Register(reg, "recording.convert", CapabilityStates.Available, null, false, false, ModesStateless, HandoffExport, HandleRecordingConvert);
        }

        static CommandEnvelope HandleRecordingRequest(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, framesDir, outputPath, format, packDir;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "framesDir", requestId, out framesDir, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "format", requestId, out format, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "packDir", requestId, out packDir, out argErr)) return argErr;

            // Live desktop recording NEVER starts unattended from CLI!
            if (string.IsNullOrEmpty(framesDir))
            {
                bool isWindows = Environment.OSVersion.Platform == PlatformID.Win32NT;
                return CommandEnvelope.Error(
                    requestId,
                    Profile,
                    isWindows ? ErrorCodes.APPROVAL_REQUIRED : ErrorCodes.UNSUPPORTED_FEATURE,
                    isWindows ? ErrorCodes.APPROVAL_REQUIRED : ErrorCodes.UNAVAILABLE_ON_THIS_HOST,
                    isWindows
                        ? "Live screen recording must be explicitly started by the user in DisplayShot Eccentric's visible recorder HUD (no unattended recording; supply --frames-dir for deterministic offline GIF/MP4 encoding)."
                        : "Live screen recording requires an interactive Windows session (supply --frames-dir for deterministic offline GIF/MP4 encoding).",
                    isWindows ? ExitCodes.ApprovalDenied : ExitCodes.UnsupportedFeature);
            }

            if (string.IsNullOrEmpty(outputPath))
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "recording.request with --frames-dir requires '--output'.", ExitCodes.InvalidArgument);

            string resolvedDir, resolvedOut;
            if (!TryResolveScopedInputPath(requestId, workspace, framesDir, out resolvedDir, out argErr)) return argErr;
            if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOut, out argErr)) return argErr;
            if (!Directory.Exists(resolvedDir))
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Frames directory does not exist.", ExitCodes.IoError);

            string[] pngs = Directory.GetFiles(resolvedDir, "*.png");
            Array.Sort(pngs, StringComparer.OrdinalIgnoreCase);
            if (pngs.Length == 0)
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "No PNG frames found in --frames-dir.", ExitCodes.InvalidArgument);

            int fps = (int)GetIntParam(parameters, "fps", 10);
            if (fps < 1 || fps > 30)
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Flag '--fps' must be between 1 and 30.", ExitCodes.InvalidArgument);
            bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);

            string fmt = string.IsNullOrEmpty(format)
                ? Path.GetExtension(resolvedOut).TrimStart('.').ToLowerInvariant()
                : format.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(fmt)) fmt = "gif";

            ArtifactReceipt receipt;
            RecordingMetrics metrics;
            string code, err;
            if (fmt == "gif")
            {
                List<AnimatedFrame> frames = new List<AnimatedFrame>();
                try
                {
                    int delayMs = Math.Max(20, (int)Math.Round(1000.0 / fps));
                    for (int i = 0; i < pngs.Length; i++)
                    {
                        Bitmap bmp;
                        ImageHeaderInfo hdr;
                        if (!ImageFileCodec.TryLoadBitmapBounded(pngs[i], out bmp, out hdr, out code, out err))
                            return CommandEnvelope.Error(requestId, Profile, code, null, "Frame[" + i + "]: " + err, ExitCodeFor(code));
                        AnimatedFrame af = new AnimatedFrame();
                        af.Image = bmp;
                        af.DelayMs = delayMs;
                        frames.Add(af);
                    }
                    if (!RecordingEngine.TryEncodeGif(frames, resolvedOut, allowOverwrite, new RecordingBudget(), out receipt, out metrics, out code, out err))
                        return CommandEnvelope.Error(requestId, Profile, code, null, err, ExitCodeFor(code));
                }
                finally
                {
                    for (int i = 0; i < frames.Count; i++) if (frames[i] != null) frames[i].Dispose();
                }
            }
            else if (fmt == "mp4")
            {
                string effectivePackDir = OfflineProviderPack.ResolvePackDir(packDir, "media_mp4");
                if (!RecordingEngine.TryEncodeMp4FromFrameFiles(pngs, fps, effectivePackDir, resolvedOut, allowOverwrite, new RecordingBudget(), out receipt, out metrics, out code, out err))
                    return CommandEnvelope.Error(requestId, Profile,
                        code == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : code,
                        code, err, code == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(code));
            }
            else
            {
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.UNSUPPORTED_FEATURE, null, "Unsupported recording format '" + fmt + "' (supported: gif, mp4).", ExitCodes.UnsupportedFeature);
            }

            JsonValue data = BuildRecordingMetricsJson(fmt, metrics);
            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Encoded " + fmt.ToUpperInvariant() + " recording (" + metrics.CapturedFrames + " frames).", data);
            env.Artifacts.Add(receipt);
            return env;
        }

        static CommandEnvelope HandleRecordingStatus(string requestId, JsonValue parameters, CliContext ctx)
        {
            string packDir;
            CommandEnvelope argErr;
            if (!TryGetOptionalPathArg(parameters, "packDir", requestId, out packDir, out argErr)) return argErr;
            string effectivePackDir = OfflineProviderPack.ResolvePackDir(packDir, "media_mp4");
            MediaCapabilityProbe probe = RecordingEngine.ProbeCapabilities(effectivePackDir);
            JsonValue data = JsonValue.Object();
            data.Set("activeRecording", JsonValue.FromBool(false));
            data.Set("capabilities", probe.ToJson());
            return CommandEnvelope.Success(requestId, Profile, "No active unattended recording; media capabilities probed.", data);
        }

        static CommandEnvelope HandleRecordingStop(string requestId, JsonValue parameters, CliContext ctx)
        {
            return HandleJobCancel(requestId, parameters, ctx);
        }

        static CommandEnvelope HandleRecordingTrim(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, inputPath, outputPath, packDir;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "packDir", requestId, out packDir, out argErr)) return argErr;

            string resolvedIn, resolvedOut;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedIn, out argErr)) return argErr;
            if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOut, out argErr)) return argErr;
            if (!File.Exists(resolvedIn))
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Input media file not found.", ExitCodes.IoError);

            int startMs = (int)GetIntParam(parameters, "startMs", 0);
            int endMs = (int)GetIntParam(parameters, "endMs", 0);
            bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);
            string effectivePackDir = OfflineProviderPack.ResolvePackDir(packDir, "media_mp4");

            ArtifactReceipt receipt;
            RecordingMetrics metrics;
            string code, err;
            if (!RecordingEngine.TryTrimMedia(resolvedIn, startMs, endMs, effectivePackDir, resolvedOut, allowOverwrite, out receipt, out metrics, out code, out err))
                return CommandEnvelope.Error(requestId, Profile,
                    code == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : code,
                    code, err, code == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(code));

            JsonValue data = BuildRecordingMetricsJson(Path.GetExtension(resolvedOut).TrimStart('.'), metrics);
            data.Set("startMs", JsonValue.FromInt(startMs));
            data.Set("endMs", JsonValue.FromInt(endMs));
            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Trimmed media to [" + startMs + ", " + endMs + "] ms.", data);
            env.Artifacts.Add(receipt);
            for (int i = 0; i < metrics.Warnings.Count; i++) env.Warnings.Add(metrics.Warnings[i]);
            return env;
        }

        static CommandEnvelope HandleRecordingConvert(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, inputPath, outputPath, packDir;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "packDir", requestId, out packDir, out argErr)) return argErr;

            string resolvedIn, resolvedOut;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedIn, out argErr)) return argErr;
            if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOut, out argErr)) return argErr;
            if (!File.Exists(resolvedIn))
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Input media file not found.", ExitCodes.IoError);

            int fps = (int)GetIntParam(parameters, "fps", 10);
            int maxWidth = (int)GetIntParam(parameters, "maxWidth", 800);
            int duration = (int)GetIntParam(parameters, "duration", 30);
            bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);
            string effectivePackDir = OfflineProviderPack.ResolvePackDir(packDir, "media_mp4");
            string outExt = Path.GetExtension(resolvedOut).TrimStart('.').ToLowerInvariant();
            if (string.IsNullOrEmpty(outExt)) outExt = "gif";

            ArtifactReceipt receipt;
            RecordingMetrics metrics;
            string code, err;
            if (!RecordingEngine.TryConvertMp4ToGif(resolvedIn, effectivePackDir, resolvedOut, fps, maxWidth, duration, allowOverwrite, out receipt, out metrics, out code, out err))
                return CommandEnvelope.Error(requestId, Profile,
                    code == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : code,
                    code, err, code == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(code));

            string msg = outExt == "gif"
                ? ("Converted media to bounded animated GIF (" + metrics.CapturedFrames + " frames, " + metrics.TotalDurationMs + " ms).")
                : ("Converted media to bounded animated GIF output (" + metrics.CapturedFrames + " frames, " + metrics.TotalDurationMs + " ms).");
            JsonValue data = BuildRecordingMetricsJson("gif", metrics);
            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, msg, data);
            env.Artifacts.Add(receipt);
            return env;
        }

        static JsonValue BuildRecordingMetricsJson(string format, RecordingMetrics m)
        {
            JsonValue o = JsonValue.Object();
            o.Set("format", JsonValue.FromString(format ?? ""));
            o.Set("capturedFrames", JsonValue.FromInt(m.CapturedFrames));
            o.Set("droppedFrames", JsonValue.FromInt(m.DroppedFrames));
            o.Set("totalDurationMs", JsonValue.FromInt(m.TotalDurationMs));
            o.Set("effectiveFps", JsonValue.FromDouble(m.EffectiveFps));
            o.Set("reencoded", JsonValue.FromBool(m.Reencoded));
            o.Set("audioRecorded", JsonValue.FromBool(false));
            o.Set("stopReason", JsonValue.FromString(m.StopReason ?? "completed"));
            return o;
        }
    }
}
