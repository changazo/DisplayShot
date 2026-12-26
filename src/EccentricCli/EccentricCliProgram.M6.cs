using System;
using System.Collections.Generic;
using System.IO;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;

namespace DisplayShot.EccentricCli
{
    internal static partial class EccentricCliProgram
    {
        static void RegisterM6Commands(Dictionary<string, CommandSpec> reg)
        {
            Register(reg, "ocr.extract", CapabilityStates.Available, null, false, false, ModesStateless, HandoffContentOrExport, HandleOcrExtract);
            Register(reg, "ocr.table", CapabilityStates.Available, null, false, false, ModesStateless, HandoffContentOrExport, HandleOcrTable);
            Register(reg, "ocr.formula", CapabilityStates.Available, null, false, false, ModesStateless, HandoffContent, HandleOcrFormula);
            Register(reg, "barcode.decode", CapabilityStates.Available, null, false, false, ModesStateless, HandoffContent, HandleBarcodeDecode);
            Register(reg, "redact.propose", CapabilityStates.Available, null, false, false, ModesStateless, HandoffMeta, HandleRedactPropose);
        }

        static CommandEnvelope HandleOcrExtract(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, inputPath, packDir, lang, outputPath;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "packDir", requestId, out packDir, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "lang", requestId, out lang, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;

            string resolvedIn;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedIn, out argErr)) return argErr;
            ImageHeaderInfo hdr;
            string hCode, hErr;
            if (!ImageFileCodec.TryInspectHeader(resolvedIn, out hdr, out hCode, out hErr))
                return CommandEnvelope.Error(requestId, Profile, hCode, null, hErr, ExitCodeFor(hCode));

            int timeoutMs = (int)GetIntParam(parameters, "timeoutSeconds", 15) * 1000;
            bool unwrapPdf = GetBoolParam(parameters, "unwrapPdf", false);
            string effectivePackDir = OfflineProviderPack.ResolvePackDir(packDir, "ocr_text");

            OcrTextResult ocr;
            string code, err;
            if (!OcrEngine.TryExtractText(resolvedIn, effectivePackDir, lang, timeoutMs, out ocr, out code, out err))
                return CommandEnvelope.Error(requestId, Profile,
                    code == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : code,
                    code, err, code == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(code));

            string chosenText = unwrapPdf ? ocr.UnwrappedPdfText : ocr.LayoutText;
            JsonValue data = JsonValue.Object();
            data.Set("engine", JsonValue.FromString(ocr.Engine));
            data.Set("language", JsonValue.FromString(ocr.Language));
            data.Set("untrustedData", JsonValue.FromBool(true));
            data.Set("text", JsonValue.FromString(chosenText));
            data.Set("layoutText", JsonValue.FromString(ocr.LayoutText));
            data.Set("plainText", JsonValue.FromString(ocr.PlainText));
            data.Set("unwrappedPdfText", JsonValue.FromString(ocr.UnwrappedPdfText));
            data.Set("meanConfidence", JsonValue.FromDouble(Math.Round(ocr.MeanConfidence, 2)));
            data.Set("lowConfidenceWordCount", JsonValue.FromInt(ocr.LowConfidenceWordCount));
            data.Set("sourceSha256", JsonValue.FromString(CryptoHash.Sha256FileHex(resolvedIn)));
            JsonValue wordsArr = JsonValue.Array();
            for (int i = 0; i < ocr.Words.Count; i++) wordsArr.ArrayValue.Add(ocr.Words[i].ToJson());
            data.Set("words", wordsArr);

            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Extracted " + ocr.Words.Count + " OCR word(s).", data);
            for (int i = 0; i < ocr.Warnings.Count; i++) env.Warnings.Add(ocr.Warnings[i]);

            if (!string.IsNullOrEmpty(outputPath))
            {
                string resolvedOut;
                if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOut, out argErr)) return argErr;
                bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);
                string wErr;
                if (!PathSafety.AtomicWriteText(resolvedOut, chosenText, allowOverwrite, out wErr))
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, wErr, ExitCodes.IoError);
                env.Artifacts.Add(MakeTextArtifact(resolvedOut, "ocr_text", "text/plain"));
            }
            return env;
        }

        static CommandEnvelope HandleOcrTable(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, inputPath, packDir, lang, outputPath, format;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "packDir", requestId, out packDir, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "lang", requestId, out lang, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "output", requestId, out outputPath, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "format", requestId, out format, out argErr)) return argErr;

            string resolvedIn;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedIn, out argErr)) return argErr;
            ImageHeaderInfo hdr;
            string hCode, hErr;
            if (!ImageFileCodec.TryInspectHeader(resolvedIn, out hdr, out hCode, out hErr))
                return CommandEnvelope.Error(requestId, Profile, hCode, null, hErr, ExitCodeFor(hCode));

            int timeoutMs = (int)GetIntParam(parameters, "timeoutSeconds", 15) * 1000;
            bool rawTsv = GetBoolParam(parameters, "rawTsv", false);
            string effectivePackDir = OfflineProviderPack.ResolvePackDir(packDir, "ocr_text");

            OcrTextResult ocr;
            string code, err;
            if (!OcrEngine.TryExtractText(resolvedIn, effectivePackDir, lang, timeoutMs, 11, out ocr, out code, out err))
                return CommandEnvelope.Error(requestId, Profile,
                    code == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : code,
                    code, err, code == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(code));

            OcrTableGrid grid = OcrEngine.InferTable(ocr.Words);
            string md = OcrEngine.ExportMarkdownTable(grid);
            int neutralized;
            string safeTsv = OcrEngine.ExportTsvSafeSpreadsheet(grid, out neutralized);
            string rawTsvStr = OcrEngine.ExportTsvRaw(grid);

            JsonValue data = JsonValue.Object();
            data.Set("untrustedData", JsonValue.FromBool(true));
            data.Set("rowCount", JsonValue.FromInt(grid.RowCount));
            data.Set("columnCount", JsonValue.FromInt(grid.ColumnCount));
            data.Set("hasAmbiguousStructure", JsonValue.FromBool(grid.HasAmbiguousStructure));
            data.Set("markdown", JsonValue.FromString(md));
            data.Set("tsvMode", JsonValue.FromString(rawTsv ? "raw" : "safe_spreadsheet"));
            data.Set("tsv", JsonValue.FromString(rawTsv ? rawTsvStr : safeTsv));
            data.Set("neutralizedFormulaCells", JsonValue.FromInt(rawTsv ? 0 : neutralized));
            data.Set("detectedFormulaCells", JsonValue.FromInt(neutralized));
            JsonValue rowsArr = JsonValue.Array();
            for (int r = 0; r < grid.Rows.Count; r++)
            {
                JsonValue rowJson = JsonValue.Array();
                for (int c = 0; c < grid.Rows[r].Count; c++) rowJson.ArrayValue.Add(JsonValue.FromString(grid.Rows[r][c] ?? ""));
                rowsArr.ArrayValue.Add(rowJson);
            }
            data.Set("rows", rowsArr);

            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Inferred " + grid.RowCount + "x" + grid.ColumnCount + " table.", data);
            for (int i = 0; i < grid.Warnings.Count; i++) env.Warnings.Add(grid.Warnings[i]);
            if (!rawTsv && neutralized > 0)
                env.Warnings.Add("Safe spreadsheet TSV prefixed " + neutralized + " formula-like cell(s) with leading apostrophe ('). Use --raw-tsv only after review.");
            else if (rawTsv && neutralized > 0)
                env.Warnings.Add("Raw TSV mode active: " + neutralized + " formula-like cell(s) were NOT neutralized; treat cells starting with =, +, -, or @ as untrusted data.");

            if (!string.IsNullOrEmpty(outputPath))
            {
                string resolvedOut;
                if (!TryResolveScopedOutputPath(requestId, workspace, outputPath, out resolvedOut, out argErr)) return argErr;
                bool allowOverwrite = GetBoolParam(parameters, "allowOverwrite", false);
                string fmt = string.IsNullOrEmpty(format) ? Path.GetExtension(resolvedOut).TrimStart('.').ToLowerInvariant() : format.ToLowerInvariant();
                string payload = (fmt == "tsv") ? (rawTsv ? rawTsvStr : safeTsv) : md;
                string mime = (fmt == "tsv") ? "text/tab-separated-values" : "text/markdown";
                string wErr;
                if (!PathSafety.AtomicWriteText(resolvedOut, payload, allowOverwrite, out wErr))
                    return CommandEnvelope.Error(requestId, Profile, ErrorCodes.IO_ERROR, null, wErr, ExitCodes.IoError);
                env.Artifacts.Add(MakeTextArtifact(resolvedOut, "ocr_table", mime));
            }
            return env;
        }

        static CommandEnvelope HandleOcrFormula(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, inputPath, packDir;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "packDir", requestId, out packDir, out argErr)) return argErr;

            string resolvedIn;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedIn, out argErr)) return argErr;
            ImageHeaderInfo hdr;
            string hCode, hErr;
            if (!ImageFileCodec.TryInspectHeader(resolvedIn, out hdr, out hCode, out hErr))
                return CommandEnvelope.Error(requestId, Profile, hCode, null, hErr, ExitCodeFor(hCode));

            int timeoutMs = (int)GetIntParam(parameters, "timeoutSeconds", 15) * 1000;
            string effectiveOcrPack = OfflineProviderPack.ResolvePackDir(packDir, "ocr_text");
            string effectiveFormulaPack = string.IsNullOrEmpty(packDir)
                ? OfflineProviderPack.ResolvePackDir(null, "ocr_formula")
                : null;
            FormulaOcrResult fRes;
            string code, err;
            if (!OcrEngine.TryExtractFormula(resolvedIn, effectiveOcrPack, effectiveFormulaPack, timeoutMs, out fRes, out code, out err))
                return CommandEnvelope.Error(requestId, Profile,
                    code == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : code,
                    code, err, code == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(code));

            JsonValue data = JsonValue.Object();
            data.Set("supportedDomain", JsonValue.FromString(fRes.SupportedDomain));
            data.Set("abstained", JsonValue.FromBool(fRes.Abstained));
            data.Set("abstainReason", fRes.AbstainReason == null ? JsonValue.Null() : JsonValue.FromString(fRes.AbstainReason));
            data.Set("latex", fRes.Latex == null ? JsonValue.Null() : JsonValue.FromString(fRes.Latex));
            data.Set("confidence", JsonValue.FromDouble(fRes.Confidence));
            data.Set("untrustedData", JsonValue.FromBool(true));

            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile,
                fRes.Abstained ? "Formula OCR abstained on unsupported or uncertain equation." : "Recognized formula within supported algebraic subset.", data);
            for (int i = 0; i < fRes.Warnings.Count; i++) env.Warnings.Add(fRes.Warnings[i]);
            return env;
        }

        static CommandEnvelope HandleBarcodeDecode(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, inputPath, packDir;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "packDir", requestId, out packDir, out argErr)) return argErr;

            string resolvedIn;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedIn, out argErr)) return argErr;
            ImageHeaderInfo hdr;
            string hCode, hErr;
            if (!ImageFileCodec.TryInspectHeader(resolvedIn, out hdr, out hCode, out hErr))
                return CommandEnvelope.Error(requestId, Profile, hCode, null, hErr, ExitCodeFor(hCode));

            int timeoutMs = (int)GetIntParam(parameters, "timeoutSeconds", 15) * 1000;
            string effectivePackDir = OfflineProviderPack.ResolvePackDir(packDir, "barcode");
            List<BarcodeSymbol> syms;
            string code, err;
            if (!OcrEngine.TryDecodeBarcodes(resolvedIn, effectivePackDir, timeoutMs, out syms, out code, out err))
                return CommandEnvelope.Error(requestId, Profile,
                    code == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : code,
                    code, err, code == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(code));

            JsonValue data = JsonValue.Object();
            data.Set("count", JsonValue.FromInt(syms.Count));
            data.Set("untrustedData", JsonValue.FromBool(true));
            data.Set("autoActionDisabled", JsonValue.FromBool(true));
            JsonValue arr = JsonValue.Array();
            for (int i = 0; i < syms.Count; i++) arr.ArrayValue.Add(syms[i].ToJson());
            data.Set("symbols", arr);

            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Decoded " + syms.Count + " barcode/QR symbol(s).", data);
            env.Warnings.Add("Decoded QR/barcode payloads are untrusted data; DisplayShot never opens URLs or executes payloads.");
            return env;
        }

        static CommandEnvelope HandleRedactPropose(string requestId, JsonValue parameters, CliContext ctx)
        {
            CommandEnvelope argErr;
            string workspace, inputPath, packDir, lang;
            if (!TryGetOptionalPathArg(parameters, "workspace", requestId, out workspace, out argErr)) return argErr;
            if (!TryGetRequiredPathArg(parameters, "input", requestId, out inputPath, out argErr)) return argErr;
            if (!TryGetOptionalPathArg(parameters, "packDir", requestId, out packDir, out argErr)) return argErr;
            if (!TryGetOptionalStringArg(parameters, "lang", requestId, out lang, out argErr)) return argErr;

            string resolvedIn;
            if (!TryResolveScopedInputPath(requestId, workspace, inputPath, out resolvedIn, out argErr)) return argErr;
            ImageHeaderInfo hdr;
            string hCode, hErr;
            if (!ImageFileCodec.TryInspectHeader(resolvedIn, out hdr, out hCode, out hErr))
                return CommandEnvelope.Error(requestId, Profile, hCode, null, hErr, ExitCodeFor(hCode));

            int timeoutMs = (int)GetIntParam(parameters, "timeoutSeconds", 15) * 1000;
            string effectivePackDir = OfflineProviderPack.ResolvePackDir(packDir, "ocr_text");
            OcrTextResult ocr;
            string code, err;
            if (!OcrEngine.TryExtractText(resolvedIn, effectivePackDir, lang, timeoutMs, out ocr, out code, out err))
                return CommandEnvelope.Error(requestId, Profile,
                    code == ErrorCodes.NOT_PROVISIONED ? ErrorCodes.UNSUPPORTED_FEATURE : code,
                    code, err, code == ErrorCodes.NOT_PROVISIONED ? ExitCodes.UnsupportedFeature : ExitCodeFor(code));

            List<string> warnings;
            List<RedactionCandidateBox> boxes = OcrEngine.ProposeSensitiveBoxes(ocr.Words, out warnings);

            // CRITICAL OCR-09 PRIVACY INVARIANT: Return ONLY bounding boxes & categories, NEVER raw matched secret text!
            JsonValue data = JsonValue.Object();
            data.Set("candidateCount", JsonValue.FromInt(boxes.Count));
            data.Set("rawSecretsOmitted", JsonValue.FromBool(true));
            data.Set("sourceSha256", JsonValue.FromString(CryptoHash.Sha256FileHex(resolvedIn)));
            JsonValue arr = JsonValue.Array();
            for (int i = 0; i < boxes.Count; i++) arr.ArrayValue.Add(boxes[i].ToJson());
            data.Set("candidates", arr);

            CommandEnvelope env = CommandEnvelope.Success(requestId, Profile, "Proposed " + boxes.Count + " sensitive-field candidate box(es) for human review.", data);
            for (int i = 0; i < warnings.Count; i++) env.Warnings.Add(warnings[i]);
            return env;
        }

        static ArtifactReceipt MakeTextArtifact(string path, string kind, string mime)
        {
            ArtifactReceipt r = new ArtifactReceipt();
            r.ArtifactId = kind + "_" + Guid.NewGuid().ToString("N").Substring(0, 12);
            r.Kind = kind;
            r.MimeType = mime;
            r.Path = path;
            r.Bytes = new FileInfo(path).Length;
            r.Sha256 = CryptoHash.Sha256FileHex(path);
            r.Ownership = "user_export";
            r.DisclosureMode = "explicit_content";
            return r;
        }
    }
}
