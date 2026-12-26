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
        static void RegisterM5Commands(Dictionary<string, CommandSpec> reg)
        {
            Register(reg, "capture.scroll", CapabilityStates.Available, null, false, false, ModesStatelessOrOneShot, HandoffExportOrLease, HandleCaptureScroll);
        }

        static CommandEnvelope HandleCaptureScroll(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, framesDir, outputPath, cacheRoot, axisStr;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "framesDir", requestId, out framesDir, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "cacheRoot", requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "axis", requestId, out axisStr, out argErr)) return argErr;

            ScrollAxis axis = ScrollAxis.Vertical;
            if (!string.IsNullOrEmpty(axisStr))
            {
                string norm = axisStr.Trim().ToLowerInvariant();
                if (norm == "horizontal" || norm == "h") axis = ScrollAxis.Horizontal;
                else if (norm == "vertical" || norm == "v") axis = ScrollAxis.Vertical;
                else return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "Flag '--axis' must be 'vertical' or 'horizontal'.", ExitCodes.InvalidArgument);
            }

            List<string> rawFrames = new List<string>();
            JsonValue framesVal = parameters.Get("frames");
            if (framesVal != null && framesVal.Kind == JsonKind.Array)
            {
                for (int i = 0; i < framesVal.ArrayValue.Count; i++)
                {
                    if (framesVal.ArrayValue[i].Kind != JsonKind.String)
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "'frames' array entries must be strings.", ExitCodes.InvalidArgument);
                    rawFrames.Add(framesVal.ArrayValue[i].StringValue);
                }
            }
            else if (framesVal != null && framesVal.Kind == JsonKind.String)
            {
                string[] parts = framesVal.StringValue.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++) rawFrames.Add(parts[i].Trim());
            }

            if (!string.IsNullOrEmpty(framesDir))
            {
                string resolvedDir;
                if (!TryResolveScopedInputPath(requestId, workspace, framesDir, out resolvedDir, out argErr)) return argErr;
                if (!Directory.Exists(resolvedDir))
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Frames directory does not exist.", ExitCodes.IoError);
                string[] pngs = Directory.GetFiles(resolvedDir, "*.png");
                Array.Sort(pngs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < pngs.Length; i++) rawFrames.Add(pngs[i]);
            }

            if (rawFrames.Count == 0)
            {
                // Live interactive desktop scroll capture requires Windows GUI user initiation; never autonomous!
                bool isWindows = Environment.OSVersion.Platform == PlatformID.Win32NT;
                return CommandEnvelope.Error(
                    requestId,
                    Profile,
                    ErrorCodes.UNSUPPORTED_FEATURE,
                    isWindows ? ErrorCodes.APPROVAL_REQUIRED : ErrorCodes.UNAVAILABLE_ON_THIS_HOST,
                    isWindows
                        ? "Live desktop scrolling capture must be initiated interactively by the user in DisplayShot Eccentric UI (provide --frames or --frames-dir for stateless deterministic stitching)."
                        : "Live desktop scrolling capture requires an interactive Windows session (provide --frames or --frames-dir for stateless deterministic stitching).",
                    isWindows ? ExitCodes.ApprovalDenied : ExitCodes.UnsupportedFeature);
            }

            List<string> resolvedFrames = new List<string>();
            for (int i = 0; i < rawFrames.Count; i++)
            {
                string rf;
                if (!TryResolveScopedInputPath(requestId, workspace, rawFrames[i], out rf, out argErr)) return argErr;
                resolvedFrames.Add(rf);
            }

            List<Bitmap> loaded = new List<Bitmap>();
            try
            {
                for (int i = 0; i < resolvedFrames.Count; i++)
                {
                    Bitmap bmp;
                    ImageHeaderInfo hdr;
                    string lCode, lErr;
                    if (!ImageFileCodec.TryLoadBitmapBounded(resolvedFrames[i], out bmp, out hdr, out lCode, out lErr))
                        return CommandEnvelope.Error(requestId, Profile, lCode, null, "Frame[" + i + "]: " + lErr, ExitCodeFor(lCode));
                    loaded.Add(bmp);
                }

                bool bidirectional = GetBoolParam(parameters, "bidirectional", false);
                ScrollStitchResult res;
                string sCode, sErr;
                bool ok = bidirectional
                    ? ScrollStitchEngine.TryStitchBidirectional(loaded, axis, null, out res, out sCode, out sErr)
                    : ScrollStitchEngine.TryStitch(loaded, axis, null, out res, out sCode, out sErr);
                if (!ok)
                    return CommandEnvelope.Error(requestId, Profile, sCode, null, sErr, ExitCodeFor(sCode));

                using (res)
                {
                    bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);
                    JsonValue data = JsonValue.Object();
                    data.Set("axis", JsonValue.FromString(axis == ScrollAxis.Horizontal ? "horizontal" : "vertical"));
                    data.Set("bidirectional", JsonValue.FromBool(bidirectional));
                    data.Set("stitchStatus", JsonValue.FromString(res.Status));
                    data.Set("isPartial", JsonValue.FromBool(res.IsPartial));
                    data.Set("abstained", JsonValue.FromBool(res.Abstained));
                    data.Set("outputWidthPx", JsonValue.FromInt(res.OutputWidthPx));
                    data.Set("outputHeightPx", JsonValue.FromInt(res.OutputHeightPx));
                    data.Set("acceptedFrames", JsonValue.FromInt(res.AcceptedFrameCount));
                    data.Set("rejectedFrames", JsonValue.FromInt(res.RejectedFrameCount));
                    data.Set("duplicateFrames", JsonValue.FromInt(res.DuplicateFrameCount));
                    data.Set("stickyLeadPx", JsonValue.FromInt(res.StickyLeadPx));
                    data.Set("stickyTrailPx", JsonValue.FromInt(res.StickyTrailPx));
                    data.Set("meanSeamMae", JsonValue.FromDouble(Math.Round(res.MeanSeamMae, 3)));
                    JsonValue logArr = JsonValue.Array();
                    for (int i = 0; i < res.FrameLog.Count; i++) logArr.ArrayValue.Add(res.FrameLog[i].ToJson());
                    data.Set("frameLog", logArr);

                    if (res.Abstained)
                    {
                        CommandEnvelope abstained = CommandEnvelope.Error(
                            requestId,
                            Profile,
                            ErrorCodes.INVALID_ARGUMENT,
                            ErrorCodes.TARGET_AMBIGUOUS,
                            "Scroll stitching abstained: no reliable unambiguous overlap between frames.",
                            ExitCodes.InvalidArgument);
                        abstained.Data = data;
                        for (int i = 0; i < res.Warnings.Count; i++) abstained.Warnings.Add(res.Warnings[i]);
                        return abstained;
                    }

                    CommandEnvelope env = CommandEnvelope.Success(
                        requestId,
                        Profile,
                        res.IsPartial
                            ? "Scroll stitch produced partial output (" + res.AcceptedFrameCount + " accepted, " + res.RejectedFrameCount + " rejected)."
                            : "Stitched " + res.AcceptedFrameCount + " frames cleanly.",
                        data);
                    for (int i = 0; i < res.Warnings.Count; i++) env.Warnings.Add(res.Warnings[i]);

                    if (!string.IsNullOrEmpty(outputPath))
                    {
                        string resolvedOut;
                        if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOut, out argErr)) return argErr;
                        ArtifactReceipt receipt;
                        string wCode, wErr;
                        if (!ImageFileCodec.TrySaveBitmapAtomic(res.StitchedImage, resolvedOut, "png", 92, allowOverwrite,
                            false, "user_export", null, false, null, SourceToOutputTransform.Identity(res.OutputWidthPx, res.OutputHeightPx),
                            out receipt, out wCode, out wErr))
                            return CommandEnvelope.Error(requestId, Profile, wCode, null, wErr, ExitCodeFor(wCode));
                        env.Artifacts.Add(receipt);
                    }

                    return env;
                }
            }
            finally
            {
                for (int i = 0; i < loaded.Count; i++)
                    if (loaded[i] != null) loaded[i].Dispose();
            }
        }
    }
}
