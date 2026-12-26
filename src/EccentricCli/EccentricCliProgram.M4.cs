using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.EccentricCli
{
    internal static partial class EccentricCliProgram
    {
        static void RegisterM4Commands(Dictionary<string, CommandSpec> reg)
        {
            Register(reg, "image.compose", CapabilityStates.Available, null, false, false, ModesStateless, HandoffExportOrLease, HandleImageCompose);
            Register(reg, "settings.diagnostics", CapabilityStates.Available, null, false, false, ModesStateless, HandoffMetaOrExport, HandleSettingsDiagnostics);
            Register(reg, "settings.export", CapabilityStates.Available, null, false, false, ModesStateless, HandoffExport, HandleSettingsExport);
            Register(reg, "settings.import_preview", CapabilityStates.Available, null, false, false, ModesStateless, HandoffMeta, HandleSettingsImportPreview);
        }

        static CommandEnvelope HandleImageCompose(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, outputPath, outputDir, cacheRoot, specPath, format, template;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "outputDir", requestId, out outputDir, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "cacheRoot", requestId, out cacheRoot, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "spec", requestId, out specPath, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "format", requestId, out format, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "filenameTemplate", requestId, out template, out argErr)) return argErr;

            bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);
            int jpegQuality = (int)GetIntParam(parameters, "quality", 92);
            int sequence = (int)GetIntParam(parameters, "sequence", 1);

            List<string> rawInputs = new List<string>();
            JsonValue inputsVal = parameters.Get("inputs");
            if (inputsVal != null && inputsVal.Kind == JsonKind.Array)
            {
                for (int i = 0; i < inputsVal.ArrayValue.Count; i++)
                {
                    if (inputsVal.ArrayValue[i].Kind != JsonKind.String)
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, "Every entry in 'inputs' must be a string path.", ExitCodes.InvalidArgument);
                    rawInputs.Add(inputsVal.ArrayValue[i].StringValue);
                }
            }
            else if (inputsVal != null && inputsVal.Kind == JsonKind.String)
            {
                string[] parts = inputsVal.StringValue.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                for (int i = 0; i < parts.Length; i++) rawInputs.Add(parts[i].Trim());
            }
            string singleInput;
            if (!TryGetOptionalPathArg(parameters, "input", requestId, out singleInput, out argErr)) return argErr;
            if (!string.IsNullOrEmpty(singleInput)) rawInputs.Add(singleInput);

            if (rawInputs.Count == 0)
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "image.compose requires '--inputs' or '--input'.", ExitCodes.InvalidArgument);

            List<string> resolvedInputs = new List<string>();
            for (int i = 0; i < rawInputs.Count; i++)
            {
                string ri;
                if (!TryResolveScopedInputPath(requestId, workspace, rawInputs[i], out ri, out argErr)) return argErr;
                resolvedInputs.Add(ri);
            }

            ComposeSpec spec = new ComposeSpec();
            bool usedSpec = false;
            JsonValue inlineSpec = parameters.Get("specObject");
            if (!string.IsNullOrEmpty(specPath))
            {
                string resolvedSpec;
                if (!TryResolveScopedInputPath(requestId, workspace, specPath, out resolvedSpec, out argErr)) return argErr;
                if (!File.Exists(resolvedSpec))
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Compose spec file not found.", ExitCodes.IoError);
                JsonValue parsedSpec;
                try { parsedSpec = StrictJson.Parse(File.ReadAllText(resolvedSpec)); }
                catch (JsonValidationException jex)
                {
                    int ec = jex.ErrorCode == ErrorCodes.LIMIT_EXCEEDED ? ExitCodes.LimitExceeded : ExitCodes.InvalidArgument;
                    return CommandEnvelope.Error(requestId, Profile, jex.ErrorCode, ErrorCodes.SCHEMA_VALIDATION_FAILED, jex.Message, ec);
                }
                string sCode, sErr;
                if (!ComposeSpec.TryParse(parsedSpec, out spec, out sCode, out sErr))
                    return CommandEnvelope.Error(requestId, Profile, sCode, ErrorCodes.SCHEMA_VALIDATION_FAILED, sErr, ExitCodeFor(sCode));
                usedSpec = true;
            }
            else if (inlineSpec != null && inlineSpec.Kind == JsonKind.Object)
            {
                string sCode, sErr;
                if (!ComposeSpec.TryParse(inlineSpec, out spec, out sCode, out sErr))
                    return CommandEnvelope.Error(requestId, Profile, sCode, ErrorCodes.SCHEMA_VALIDATION_FAILED, sErr, ExitCodeFor(sCode));
                usedSpec = true;
            }
            else
            {
                spec.Layout = rawInputs.Count > 1 ? "horizontal" : "single";
                spec.Columns = 2;
                spec.GapPx = 16;
                spec.RoundedCornersPx = 0;
                spec.PadTop = 0; spec.PadRight = 0; spec.PadBottom = 0; spec.PadLeft = 0;
                spec.AspectRatio = "auto";
                spec.Background = new ComposeBackgroundSpec();
                spec.Background.Kind = "transparent";
                spec.JpegQuality = jpegQuality;
            }

            List<string> composeWarnings = new List<string>();
            bool anyDirectStyleOverride = false;

            if (parameters.Get("layout") != null)
            {
                spec.Layout = GetStringParam(parameters, "layout", spec.Layout);
                anyDirectStyleOverride = true;
            }
            if (parameters.Get("columns") != null)
            {
                spec.Columns = (int)GetIntParam(parameters, "columns", spec.Columns);
                anyDirectStyleOverride = true;
            }
            if (parameters.Get("gap") != null)
            {
                spec.GapPx = (int)GetIntParam(parameters, "gap", spec.GapPx);
                anyDirectStyleOverride = true;
            }
            if (parameters.Get("rounded") != null)
            {
                spec.RoundedCornersPx = (int)GetIntParam(parameters, "rounded", spec.RoundedCornersPx);
                anyDirectStyleOverride = true;
            }
            if (parameters.Get("padding") != null)
            {
                int pad = (int)GetIntParam(parameters, "padding", 0);
                spec.PadTop = pad; spec.PadRight = pad; spec.PadBottom = pad; spec.PadLeft = pad;
                anyDirectStyleOverride = true;
            }
            if (parameters.Get("aspect") != null)
            {
                spec.AspectRatio = GetStringParam(parameters, "aspect", spec.AspectRatio);
                anyDirectStyleOverride = true;
            }
            if (parameters.Get("shadow") != null)
            {
                bool shadowOn = GetBoolParam(parameters, "shadow", false);
                if (spec.Shadow == null) spec.Shadow = new ComposeShadowSpec();
                spec.Shadow.Enabled = shadowOn;
                anyDirectStyleOverride = true;
            }
            if (parameters.Get("background") != null)
            {
                string bg = GetStringParam(parameters, "background", "transparent");
                if (bg == "transparent")
                {
                    spec.Background = new ComposeBackgroundSpec();
                    spec.Background.Kind = "transparent";
                }
                else if (bg.StartsWith("#", StringComparison.Ordinal))
                {
                    spec.Background = new ComposeBackgroundSpec();
                    spec.Background.Kind = "solid";
                    spec.Background.ColorHex = bg;
                }
                else
                {
                    ComposeBackgroundSpec preset;
                    if (ComposeBackgroundSpec.TryFromPreset(bg, out preset)) spec.Background = preset;
                }
                anyDirectStyleOverride = true;
            }
            if (parameters.Get("watermark") != null)
            {
                string wm = GetStringParam(parameters, "watermark", "");
                if (!string.IsNullOrEmpty(wm))
                {
                    spec.Watermark = new ComposeWatermarkSpec();
                    spec.Watermark.Mode = "text";
                    spec.Watermark.Text = wm;
                    spec.Watermark.Position = "bottom_right";
                    spec.Watermark.Opacity = 0.55;
                }
                anyDirectStyleOverride = true;
            }
            JsonValue scVal = parameters.Get("scale");
            double sc;
            if (scVal != null && scVal.AsDouble(out sc))
            {
                spec.Scale = sc;
                anyDirectStyleOverride = true;
            }
            if (usedSpec && anyDirectStyleOverride)
            {
                composeWarnings.Add("Direct CLI/MCP styling arguments were merged on top of composeSpec (explicit flags take precedence).");
            }

            if (!string.IsNullOrEmpty(format)) spec.OutputFormat = format;
            if (parameters.Get("quality") != null) spec.JpegQuality = jpegQuality;

            if (string.IsNullOrEmpty(outputPath) && string.IsNullOrEmpty(outputDir) && string.IsNullOrEmpty(cacheRoot)
                && ctx != null && !string.IsNullOrEmpty(ctx.ProfileArg))
            {
                cacheRoot = Path.Combine(ctx.ProfileArg, "cache");
            }

            List<Bitmap> loaded = new List<Bitmap>();
            try
            {
                for (int i = 0; i < resolvedInputs.Count; i++)
                {
                    Bitmap bmp;
                    ImageHeaderInfo hdr;
                    string lCode, lErr;
                    if (!ImageFileCodec.TryLoadBitmapBounded(resolvedInputs[i], out bmp, out hdr, out lCode, out lErr))
                        return CommandEnvelope.Error(requestId, Profile, lCode, null, "Input[" + i + "]: " + lErr, ExitCodeFor(lCode));
                    loaded.Add(bmp);
                }

                ComposeResult res;
                string cCode, cErr;
                if (!BeautifyComposeEngine.TryCompose(loaded, spec, out res, out cCode, out cErr))
                    return CommandEnvelope.Error(requestId, Profile, cCode, null, cErr, ExitCodeFor(cCode));

                using (res)
                {
                    string outFmt = string.IsNullOrEmpty(spec.OutputFormat) ? "png" : spec.OutputFormat.ToLowerInvariant();
                    string ext = outFmt == "jpeg" || outFmt == "jpg" ? ".jpg" : "." + outFmt;

                    string targetPath = null;
                    if (!string.IsNullOrEmpty(outputPath))
                    {
                        if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out targetPath, out argErr)) return argErr;
                    }
                    else if (!string.IsNullOrEmpty(outputDir))
                    {
                        string resolvedDir;
                        if (!TryResolveScopedOutputPath(requestId, workspace, outputDir, out resolvedDir, out argErr)) return argErr;
                        string tpl = !string.IsNullOrEmpty(template) ? template : (!string.IsNullOrEmpty(spec.FilenameTemplate) ? spec.FilenameTemplate : "DisplayShot_Compose_{yyyy}-{MM}-{dd}_{w}x{h}_{seq}");
                        string baseName = PathSafety.ExpandFilenameTemplate(tpl, DateTime.Now, res.OutputWidthPx, res.OutputHeightPx, sequence, Profile.Id);
                        Directory.CreateDirectory(resolvedDir);
                        targetPath = PathSafety.UniquePath(resolvedDir, baseName, ext);
                    }
                    else if (string.IsNullOrEmpty(cacheRoot))
                    {
                        return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "image.compose requires '--output', '--output-dir', or '--cache-root'.", ExitCodes.InvalidArgument);
                    }

                    ArtifactReceipt receipt;
                    string sCode, sErr;
                    if (!string.IsNullOrEmpty(targetPath))
                    {
                        if (!ImageFileCodec.TrySaveBitmapAtomic(res.Image, targetPath, outFmt, spec.JpegQuality, allowOverwrite,
                            false, "user_export", null, false, null, SourceToOutputTransform.Identity(res.OutputWidthPx, res.OutputHeightPx),
                            out receipt, out sCode, out sErr))
                            return CommandEnvelope.Error(requestId, Profile, sCode, null, sErr, ExitCodeFor(sCode));
                    }
                    else
                    {
                        string resolvedCache;
                        if (!TryResolveScopedOutputPath(requestId, workspace, cacheRoot, out resolvedCache, out argErr)) return argErr;
                        ArtifactLeaseStore store = new ArtifactLeaseStore(resolvedCache);
                        byte[] encoded;
                        using (MemoryStream ms = new MemoryStream())
                        {
                            res.Image.Save(ms, System.Drawing.Imaging.ImageFormat.Png);
                            encoded = ms.ToArray();
                        }
                        LeaseEntry lease;
                        if (!store.CreateLeasedArtifact(encoded, ".png", "composed_image", "image/png", res.OutputWidthPx, res.OutputHeightPx,
                            Profile.Id, ResourceBudgets.DefaultLeaseMinutes, false, out lease, out sCode, out sErr))
                            return CommandEnvelope.Error(requestId, Profile, sCode, null, sErr, ExitCodeFor(sCode));
                        receipt = new ArtifactReceipt();
                        receipt.ArtifactId = lease.ArtifactId;
                        receipt.Kind = lease.Kind;
                        receipt.MimeType = lease.MimeType;
                        receipt.Path = lease.Path;
                        receipt.WidthPx = lease.WidthPx;
                        receipt.HeightPx = lease.HeightPx;
                        receipt.Bytes = lease.Bytes;
                        receipt.Sha256 = lease.Sha256;
                        receipt.Ownership = "lease";
                        receipt.ExpiresAtUtc = lease.ExpiresAtUtc;
                        receipt.DisclosureMode = "metadata_ref";
                        receipt.Transform = SourceToOutputTransform.Identity(res.OutputWidthPx, res.OutputHeightPx);
                    }

                    JsonValue data = JsonValue.Object();
                    data.Set("outputWidthPx", JsonValue.FromInt(res.OutputWidthPx));
                    data.Set("outputHeightPx", JsonValue.FromInt(res.OutputHeightPx));
                    data.Set("inputCount", JsonValue.FromInt(resolvedInputs.Count));
                    data.Set("compositorOrder", JsonValue.FromString(res.CompositorOrderSummary ?? ""));
                    JsonValue transforms = JsonValue.Array();
                    if (res.InputTransforms != null)
                    {
                        for (int i = 0; i < res.InputTransforms.Count; i++)
                        {
                            SourceToOutputTransform t = res.InputTransforms[i];
                            JsonValue tj = JsonValue.Object();
                            tj.Set("offsetX", JsonValue.FromDouble(t.OffsetX));
                            tj.Set("offsetY", JsonValue.FromDouble(t.OffsetY));
                            tj.Set("scaleX", JsonValue.FromDouble(t.ScaleX));
                            tj.Set("scaleY", JsonValue.FromDouble(t.ScaleY));
                            tj.Set("sourceWidth", JsonValue.FromInt(t.SourceWidth));
                            tj.Set("sourceHeight", JsonValue.FromInt(t.SourceHeight));
                            tj.Set("outputWidth", JsonValue.FromInt(t.OutputWidth));
                            tj.Set("outputHeight", JsonValue.FromInt(t.OutputHeight));
                            transforms.ArrayValue.Add(tj);
                        }
                    }
                    data.Set("inputTransforms", transforms);

                    CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Composed " + resolvedInputs.Count + " image(s).", data);
                    env.Artifacts.Add(receipt);
                    for (int i = 0; i < composeWarnings.Count; i++) env.Warnings.Add(composeWarnings[i]);
                    if (res.Warnings != null)
                        for (int i = 0; i < res.Warnings.Count; i++) env.Warnings.Add(res.Warnings[i]);
                    return env;
                }
            }
            finally
            {
                for (int i = 0; i < loaded.Count; i++)
                    if (loaded[i] != null) loaded[i].Dispose();
            }
        }

        static CommandEnvelope HandleSettingsDiagnostics(string requestId, JsonValue parameters, CliContext ctx)
        {
            EccentricSettings settings = string.IsNullOrEmpty(ctx.ProfileArg) ? new EccentricSettings() : new EccentricSettings(ctx.ProfileArg);
            CommandEnvelope capEnv = HandleSystemCapabilities(requestId, JsonValue.Object(), ctx);
            JsonValue capSummary = JsonValue.Object();
            if (capEnv != null && capEnv.Data != null && capEnv.Data.Kind == JsonKind.Object)
            {
                capSummary.Set("edition", capEnv.Data.Get("edition") ?? JsonValue.FromString(Profile.Id));
                JsonValue cmds = capEnv.Data.Get("commands");
                if (cmds != null && cmds.Kind == JsonKind.Array)
                {
                    int availCount = 0;
                    for (int i = 0; i < cmds.ArrayValue.Count; i++)
                    {
                        JsonValue item = cmds.ArrayValue[i];
                        if (item != null && item.Kind == JsonKind.Object && item.Get("available") != null && item.Get("available").BoolValue)
                            availCount++;
                    }
                    capSummary.Set("totalCommands", JsonValue.FromInt(cmds.ArrayValue.Count));
                    capSummary.Set("availableCommands", JsonValue.FromInt(availCount));
                }
                JsonValue provs = capEnv.Data.Get("providers");
                if (provs != null && provs.Kind == JsonKind.Array)
                {
                    capSummary.Set("providers", provs);
                }
            }
            JsonValue report = DiagnosticsReportBuilder.BuildSanitizedReport(settings, capSummary, new IntRect[0], new float[0], new List<string>(), null, null);
            WindowIsolationCapability iso = IsolatedWindowCapture.ProbeCapability();
            JsonValue isoJson = JsonValue.Object();
            isoJson.Set("wgcAvailable", JsonValue.FromBool(iso.WgcAvailable));
            isoJson.Set("wgcReason", JsonValue.FromString(iso.WgcReason ?? ""));
            isoJson.Set("transparentMarginSupported", JsonValue.FromBool(iso.TransparentMarginSupported));
            report.Set("windowIsolation", isoJson);

            CommandEnvelope argErr;
            string workspace, outputPath;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;

            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Generated sanitized local diagnostic report (no screenshots, OCR, clipboard, or secrets).", report);
            if (!string.IsNullOrEmpty(outputPath))
            {
                string resolvedOut;
                if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOut, out argErr)) return argErr;
                bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);
                string err;
                if (!DiagnosticsReportBuilder.ExportReportToFile(resolvedOut, report, allowOverwrite, out err))
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, err, ExitCodes.IoError);
                ArtifactReceipt r = new ArtifactReceipt();
                r.ArtifactId = "diag_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                r.Kind = "diagnostics";
                r.MimeType = "application/json";
                r.Path = resolvedOut;
                r.Bytes = new FileInfo(resolvedOut).Length;
                r.Sha256 = CryptoHash.Sha256FileHex(resolvedOut);
                r.Ownership = "user_export";
                r.DisclosureMode = "metadata_ref";
                env.Artifacts.Add(r);
            }
            return env;
        }

        static CommandEnvelope HandleSettingsExport(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, outputPath;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            string resolvedOut;
            if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOut, out argErr)) return argErr;

            bool includeLocalPaths = GetBoolParam(parameters, "includeLocalPaths", false);
            bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);
            EccentricSettings settings = string.IsNullOrEmpty(ctx.ProfileArg) ? new EccentricSettings() : new EccentricSettings(ctx.ProfileArg);
            string json = PreferenceTransferService.ExportPreferencesJson(settings, includeLocalPaths);
            string err;
            if (!PathSafety.AtomicWriteText(resolvedOut, json, allowOverwrite, out err))
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, err, ExitCodes.IoError);

            JsonValue data = JsonValue.Object();
            data.Set("includeLocalPaths", JsonValue.FromBool(includeLocalPaths));
            data.Set("path", JsonValue.FromString(resolvedOut));
            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Exported validated Eccentric preferences.", data);
            ArtifactReceipt r = new ArtifactReceipt();
            r.ArtifactId = "prefs_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            r.Kind = "preferences_export";
            r.MimeType = "application/json";
            r.Path = resolvedOut;
            r.Bytes = new FileInfo(resolvedOut).Length;
            r.Sha256 = CryptoHash.Sha256FileHex(resolvedOut);
            r.Ownership = "user_export";
            r.DisclosureMode = "metadata_ref";
            env.Artifacts.Add(r);
            return env;
        }

        static CommandEnvelope HandleSettingsImportPreview(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, inputPath;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            string resolvedIn;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedIn, out argErr)) return argErr;
            if (!File.Exists(resolvedIn))
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, "Preferences file not found.", ExitCodes.IoError);

            bool allowLocalPaths = GetBoolParam(parameters, "allowLocalPaths", false);
            EccentricSettings settings = string.IsNullOrEmpty(ctx.ProfileArg) ? new EccentricSettings() : new EccentricSettings(ctx.ProfileArg);
            PreferenceImportPreview preview;
            bool valid = PreferenceTransferService.PreviewImportPreferences(File.ReadAllText(resolvedIn), settings, allowLocalPaths, out preview);

            JsonValue data = JsonValue.Object();
            data.Set("valid", JsonValue.FromBool(valid));
            data.Set("schemaVersion", JsonValue.FromString(preview.SchemaVersion ?? ""));
            JsonValue changes = JsonValue.Object();
            foreach (KeyValuePair<string, string> kv in preview.Changes) changes.Set(kv.Key, JsonValue.FromString(kv.Value ?? ""));
            data.Set("changes", changes);
            JsonValue errs = JsonValue.Array();
            for (int i = 0; i < preview.Errors.Count; i++) errs.ArrayValue.Add(JsonValue.FromString(preview.Errors[i]));
            data.Set("errors", errs);
            JsonValue excl = JsonValue.Array();
            if (preview.ExcludedCategories != null)
                for (int i = 0; i < preview.ExcludedCategories.Length; i++) excl.ArrayValue.Add(JsonValue.FromString(preview.ExcludedCategories[i]));
            data.Set("excludedCategories", excl);

            if (!valid)
                return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, ErrorCodes.SCHEMA_VALIDATION_FAILED, "Preferences import validation failed.", ExitCodes.InvalidArgument);
            return CommandEnvelope.Success(requestId, Profile, "Validated preferences import preview (settings not modified).", data);
        }

        static bool GetBoolParam(JsonValue obj, string key, bool def)
        {
            if (obj == null) return def;
            JsonValue v = obj.Get(key);
            if (v != null && v.Kind == JsonKind.Bool) return v.BoolValue;
            return def;
        }

        static long GetIntParam(JsonValue obj, string key, long def)
        {
            if (obj == null) return def;
            JsonValue v = obj.Get(key);
            long n;
            if (v != null && v.AsInt(out n)) return n;
            return def;
        }

        static string GetStringParam(JsonValue obj, string key, string def)
        {
            if (obj == null) return def;
            JsonValue v = obj.Get(key);
            if (v != null && v.Kind == JsonKind.String) return v.StringValue;
            return def;
        }

        static int ExitCodeFor(string code)
        {
            if (code == ErrorCodes.LIMIT_EXCEEDED) return ExitCodes.LimitExceeded;
            if (code == ErrorCodes.UNSUPPORTED_FEATURE) return ExitCodes.UnsupportedFeature;
            if (code == ErrorCodes.IO_ERROR || code == ErrorCodes.NEEDS_WRITABLE_ROOT) return ExitCodes.IoError;
            if (code == ErrorCodes.REVISION_CONFLICT || code == ErrorCodes.BUSY || code == ErrorCodes.INSTANCE_CONFLICT) return ExitCodes.BusyOrConflict;
            if (code == ErrorCodes.SESSION_EXPIRED || code == ErrorCodes.STALE_HANDLE) return ExitCodes.SessionExpired;
            if (code == ErrorCodes.APPROVAL_REQUIRED || code == ErrorCodes.APPROVAL_DENIED) return ExitCodes.ApprovalDenied;
            if (code == ErrorCodes.VERSION_MISMATCH || code == ErrorCodes.EDITION_MISMATCH) return ExitCodes.VersionOrEditionMismatch;
            return ExitCodes.InvalidArgument;
        }
    }
}
