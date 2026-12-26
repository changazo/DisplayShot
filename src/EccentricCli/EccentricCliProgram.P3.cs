using System;
using System.Collections.Generic;
using System.IO;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.EccentricCli
{
    internal static partial class EccentricCliProgram
    {
        static void RegisterP3Commands(Dictionary<string, CommandSpec> reg)
        {
            bool isWin = CooperativeCaptureLease.IsWindowsPlatform();
            Register(reg, "recording.crop", CapabilityStates.Available, null, false, false, ModesStateless, HandoffExport, HandleRecordingCrop);
            Register(reg, "ocr.translate", CapabilityStates.Available, null, false, false, ModesStateless, HandoffContentOrExport, HandleOcrTranslate);
            Register(reg, "settings.appearance", CapabilityStates.Available, null, false, false, ModesStateless, HandoffMeta, HandleSettingsAppearance);
            Register(reg, "pointing.status", CapabilityStates.Available, null, false, false, ModesLive, HandoffMeta, HandlePointingStatus);
            Register(reg, "pointing.start",
                isWin ? CapabilityStates.Available : CapabilityStates.UnavailableOnThisHost,
                isWin ? null : "Scoped transient live desktop pointing (P3-06 / R-38) requires Windows UI window/region selection and recovery-route verification.",
                true, true, ModesLive, HandoffMeta, HandlePointingStart);
        }

        static CommandEnvelope HandleRecordingCrop(string requestId, JsonValue parameters, CliContext ctx)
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

            int x = (int)GetIntParam(parameters, "x", -1);
            int y = (int)GetIntParam(parameters, "y", -1);
            int w = (int)GetIntParam(parameters, "width", 0);
            int h = (int)GetIntParam(parameters, "height", 0);
            bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);
            string effectivePackDir = OfflineProviderPack.ResolvePackDir(packDir, "media_mp4");

            ArtifactReceipt receipt;
            RecordingMetrics metrics;
            string code, err;
            if (!RecordingEngine.TryCropMedia(resolvedIn, new IntRect(x, y, w, h), effectivePackDir, resolvedOut, allowOverwrite, out receipt, out metrics, out code, out err))
                return CommandEnvelope.Error(requestId, Profile,
                    code == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : code,
                    code, err, code == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(code));

            JsonValue data = BuildRecordingMetricsJson(Path.GetExtension(resolvedOut).TrimStart('.'), metrics);
            data.Set("cropRect", LivePointingEngine.RectToJson(new IntRect(x, y, w, h)));
            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Cropped media to " + w + "x" + h + " px (original preserved).", data);
            env.Artifacts.Add(receipt);
            for (int i = 0; i < metrics.Warnings.Count; i++) env.Warnings.Add(metrics.Warnings[i]);
            return env;
        }

        static CommandEnvelope HandleOcrTranslate(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, inputPath, textArg, ocrPackDir, translatePackDir, fromLang, toLang, outputPath;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "text", requestId, out textArg, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "packDir", requestId, out ocrPackDir, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "translatePackDir", requestId, out translatePackDir, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "from", requestId, out fromLang, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "to", requestId, out toLang, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;

            int timeoutMs = (int)GetIntParam(parameters, "timeoutSeconds", 15) * 1000;
            string sourceText = textArg;

            if (string.IsNullOrEmpty(sourceText))
            {
                if (string.IsNullOrEmpty(inputPath))
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.INVALID_ARGUMENT, null, "ocr.translate requires either '--input <image>' or '--text <string>'.", ExitCodes.InvalidArgument);
                string resolvedIn;
                if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedIn, out argErr)) return argErr;
                string effectiveOcrPack = OfflineProviderPack.ResolvePackDir(ocrPackDir, "ocr_text");
                OcrTextResult ocr;
                string oCode, oErr;
                if (!OcrEngine.TryExtractText(resolvedIn, effectiveOcrPack, fromLang, timeoutMs, out ocr, out oCode, out oErr))
                    return CommandEnvelope.Error(requestId, Profile,
                        oCode == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : oCode,
                        oCode, oErr, oCode == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(oCode));
                sourceText = ocr.PlainText;
            }

            string rawTranslatePack = !string.IsNullOrEmpty(translatePackDir) ? translatePackDir : ocrPackDir;
            string effectiveTranslatePack = OfflineProviderPack.ResolvePackDir(rawTranslatePack, "translate");
            string translated, engineName, code, err;
            List<string> warnings;
            if (!OcrEngine.TryTranslateOffline(sourceText, effectiveTranslatePack, fromLang, toLang, timeoutMs, out translated, out engineName, out warnings, out code, out err))
                return CommandEnvelope.Error(requestId, Profile,
                    code == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : code,
                    code, err, code == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(code));

            JsonValue data = JsonValue.Object();
            data.Set("engine", JsonValue.FromString(engineName));
            data.Set("fromLang", JsonValue.FromString(string.IsNullOrEmpty(fromLang) ? "auto" : fromLang));
            data.Set("toLang", JsonValue.FromString(string.IsNullOrEmpty(toLang) ? "en" : toLang));
            data.Set("untrustedData", JsonValue.FromBool(true));
            data.Set("reviewRequired", JsonValue.FromBool(true));
            data.Set("sourceText", JsonValue.FromString(sourceText));
            data.Set("translatedText", JsonValue.FromString(translated));

            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Translated text offline via vetted pack.", data);
            for (int i = 0; i < warnings.Count; i++) env.Warnings.Add(warnings[i]);

            if (!string.IsNullOrEmpty(outputPath))
            {
                string resolvedOut;
                if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOut, out argErr)) return argErr;
                bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);
                string wErr;
                if (!PathSafety.AtomicWriteText(resolvedOut, translated, allowOverwrite, out wErr))
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, wErr, ExitCodes.IoError);
                env.Artifacts.Add(MakeTextArtifact(resolvedOut, "ocr_translation", "text/plain"));
            }
            return env;
        }

        static CommandEnvelope HandleSettingsAppearance(string requestId, JsonValue parameters, CliContext ctx)
        {
            EccentricSettings settings = string.IsNullOrEmpty(ctx.ProfileArg) ? EccentricSettings.Current : new EccentricSettings(ctx.ProfileArg);
            EccentricThemeMode req = EccentricPalette.ParseMode(settings.AppearanceTheme);
            EccentricPalette pal = EccentricPalette.ForMode(req);
            JsonValue data = JsonValue.Object();
            data.Set("requestedTheme", JsonValue.FromString(EccentricPalette.FormatMode(pal.RequestedMode)));
            data.Set("resolvedTheme", JsonValue.FromString(EccentricPalette.FormatMode(pal.ResolvedMode)));
            data.Set("backgroundHex", JsonValue.FromString("#" + pal.Background.R.ToString("X2") + pal.Background.G.ToString("X2") + pal.Background.B.ToString("X2")));
            data.Set("accentHex", JsonValue.FromString("#" + pal.Grape.R.ToString("X2") + pal.Grape.G.ToString("X2") + pal.Grape.B.ToString("X2")));
            return CommandEnvelope.Success(requestId, Profile, "Eccentric appearance theme inspected (read-only).", data);
        }

        static CommandEnvelope HandlePointingStatus(string requestId, JsonValue parameters, CliContext ctx)
        {
            JsonValue data = JsonValue.Object();
            data.Set("active", JsonValue.FromBool(false));
            data.Set("requiresInteractiveUserSelection", JsonValue.FromBool(true));
            data.Set("autoHideOnStaleFrame", JsonValue.FromBool(true));
            data.Set("passiveObservationSupported", JsonValue.FromBool(false));
            return CommandEnvelope.Success(requestId, Profile, "Scoped transient live pointing (P3-06 / R-38) is inactive until user-initiated.", data);
        }

        static CommandEnvelope HandlePointingStart(string requestId, JsonValue parameters, CliContext ctx)
        {
            bool isWindows = Environment.OSVersion.Platform == PlatformID.Win32NT;
            return CommandEnvelope.Error(
                requestId,
                Profile,
                isWindows ? ErrorCodes.APPROVAL_REQUIRED : ErrorCodes.UNSUPPORTED_FEATURE,
                isWindows ? ErrorCodes.APPROVAL_REQUIRED : ErrorCodes.UNAVAILABLE_ON_THIS_HOST,
                "Scoped transient live desktop pointing (P3-06 / R-38) requires explicit interactive user window/region selection and recovery-route verification in DisplayShot Eccentric UI.",
                isWindows ? ExitCodes.ApprovalDenied : ExitCodes.UnsupportedFeature);
        }
    }
}
