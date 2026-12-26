using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace DisplayShot.Common
{
    public sealed class CaptureHandoffRequest
    {
        public string SchemaVersion;
        public int ProtocolMajor;
        public int ProtocolMinor;
        public string Edition;
        public string RequestId;
        public string CorrelationId;
        public string Mode;
        public int DelaySeconds;
        public int? MonitorIndex;
        public string OutputPath;
        public string CacheRoot;
        public bool AllowOverwrite;
        public DateTime DeadlineUtc;
        public string CallerLabel;
        public string ResultFilePath;

        public CaptureHandoffRequest()
        {
            SchemaVersion = "1.0";
            ProtocolMajor = 1;
            ProtocolMinor = 0;
            Mode = "interactive";
            DeadlineUtc = DateTime.UtcNow.AddMinutes(2);
        }

        public JsonValue ToJson()
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("schemaVersion", JsonValue.FromString(SchemaVersion ?? "1.0"));
            obj.Set("protocolMajor", JsonValue.FromInt(ProtocolMajor));
            obj.Set("protocolMinor", JsonValue.FromInt(ProtocolMinor));
            obj.Set("edition", JsonValue.FromString(Edition ?? ""));
            obj.Set("requestId", JsonValue.FromString(RequestId ?? ""));
            obj.Set("correlationId", JsonValue.FromString(CorrelationId ?? ""));
            obj.Set("mode", JsonValue.FromString(Mode ?? "interactive"));
            obj.Set("delaySeconds", JsonValue.FromInt(DelaySeconds));
            obj.Set("monitorIndex", MonitorIndex.HasValue ? JsonValue.FromInt(MonitorIndex.Value) : JsonValue.Null());
            obj.Set("outputPath", OutputPath != null ? JsonValue.FromString(OutputPath) : JsonValue.Null());
            obj.Set("cacheRoot", CacheRoot != null ? JsonValue.FromString(CacheRoot) : JsonValue.Null());
            obj.Set("allowOverwrite", JsonValue.FromBool(AllowOverwrite));
            obj.Set("deadlineUtc", JsonValue.FromString(DeadlineUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)));
            obj.Set("callerLabel", CallerLabel != null ? JsonValue.FromString(CallerLabel) : JsonValue.Null());
            obj.Set("resultFilePath", JsonValue.FromString(ResultFilePath ?? ""));
            return obj;
        }

        public static bool TryFromJson(
            JsonValue json,
            out CaptureHandoffRequest req,
            out string code,
            out string error)
        {
            req = null;
            if (json == null || json.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Capture handoff request must be a JSON object.";
                return false;
            }

            string[] allowedKeys = new string[]
            {
                "schemaVersion", "protocolMajor", "protocolMinor", "edition", "requestId",
                "correlationId", "mode", "delaySeconds", "monitorIndex", "outputPath",
                "cacheRoot", "allowOverwrite", "deadlineUtc", "callerLabel", "resultFilePath"
            };
            if (!AnnotationPlanParser.EnsureAllowedKeys(json, allowedKeys, "captureHandoffRequest", out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            JsonValue sv = json.Get("schemaVersion");
            if (sv == null || sv.Kind != JsonKind.String)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Capture handoff request requires string 'schemaVersion'.";
                return false;
            }
            if (!string.Equals(sv.StringValue, "1.0", StringComparison.Ordinal))
            {
                code = ErrorCodes.VERSION_MISMATCH;
                error = "Unsupported capture handoff schemaVersion '" + sv.StringValue + "'. Expected '1.0'.";
                return false;
            }

            int pMajor, pMinor;
            if (!AnnotationPlanParser.TryGetRequiredBoundedInt(json, "protocolMajor", 0, int.MaxValue, out pMajor, out error)
                || !AnnotationPlanParser.TryGetRequiredBoundedInt(json, "protocolMinor", 0, int.MaxValue, out pMinor, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            JsonValue edV = json.Get("edition");
            if (edV == null || edV.Kind != JsonKind.String || edV.StringValue.Length == 0)
            {
                code = ErrorCodes.EDITION_MISMATCH;
                error = "Capture handoff request requires non-empty 'edition'.";
                return false;
            }

            JsonValue reqIdV = json.Get("requestId");
            if (reqIdV == null || reqIdV.Kind != JsonKind.String || reqIdV.StringValue.Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Capture handoff request requires non-empty 'requestId'.";
                return false;
            }

            JsonValue corrV = json.Get("correlationId");
            string corrId = (corrV != null && corrV.Kind == JsonKind.String) ? corrV.StringValue : "";

            JsonValue modeV = json.Get("mode");
            if (modeV == null || modeV.Kind != JsonKind.String || !IsValidMode(modeV.StringValue))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Capture handoff 'mode' must be one of: interactive, delay, monitor, repeat.";
                return false;
            }

            int delaySeconds = 0;
            JsonValue delayV = json.Get("delaySeconds");
            if (delayV != null && delayV.Kind != JsonKind.Null)
            {
                if (!AnnotationPlanParser.TryGetBoundedInt(delayV, "delaySeconds", 0, 300, out delaySeconds, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
            }

            int? monitorIndex = null;
            JsonValue monV = json.Get("monitorIndex");
            if (monV != null && monV.Kind != JsonKind.Null)
            {
                int mIdx;
                if (!AnnotationPlanParser.TryGetBoundedInt(monV, "monitorIndex", 0, 64, out mIdx, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                monitorIndex = mIdx;
            }

            string outputPath = null;
            JsonValue outV = json.Get("outputPath");
            if (outV != null && outV.Kind != JsonKind.Null)
            {
                if (outV.Kind != JsonKind.String)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Capture handoff 'outputPath' must be a string or null.";
                    return false;
                }
                outputPath = outV.StringValue;
            }

            string cacheRoot = null;
            JsonValue cacheV = json.Get("cacheRoot");
            if (cacheV != null && cacheV.Kind != JsonKind.Null)
            {
                if (cacheV.Kind != JsonKind.String)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Capture handoff 'cacheRoot' must be a string or null.";
                    return false;
                }
                cacheRoot = cacheV.StringValue;
            }

            bool allowOverwrite = false;
            JsonValue owV = json.Get("allowOverwrite");
            if (owV != null && owV.Kind != JsonKind.Null)
            {
                if (owV.Kind != JsonKind.Bool)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Capture handoff 'allowOverwrite' must be a boolean.";
                    return false;
                }
                allowOverwrite = owV.BoolValue;
            }

            JsonValue dlV = json.Get("deadlineUtc");
            DateTime deadlineUtc;
            if (dlV == null || dlV.Kind != JsonKind.String
                || !DateTime.TryParse(dlV.StringValue, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out deadlineUtc))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Capture handoff 'deadlineUtc' must be a valid ISO-8601 UTC timestamp.";
                return false;
            }

            string callerLabel = null;
            JsonValue clV = json.Get("callerLabel");
            if (clV != null && clV.Kind != JsonKind.Null)
            {
                if (clV.Kind != JsonKind.String)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Capture handoff 'callerLabel' must be a string or null.";
                    return false;
                }
                callerLabel = clV.StringValue;
            }

            JsonValue rfV = json.Get("resultFilePath");
            if (rfV == null || rfV.Kind != JsonKind.String || rfV.StringValue.Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Capture handoff request requires non-empty 'resultFilePath'.";
                return false;
            }

            req = new CaptureHandoffRequest();
            req.SchemaVersion = "1.0";
            req.ProtocolMajor = pMajor;
            req.ProtocolMinor = pMinor;
            req.Edition = edV.StringValue;
            req.RequestId = reqIdV.StringValue;
            req.CorrelationId = corrId;
            req.Mode = modeV.StringValue;
            req.DelaySeconds = delaySeconds;
            req.MonitorIndex = monitorIndex;
            req.OutputPath = outputPath;
            req.CacheRoot = cacheRoot;
            req.AllowOverwrite = allowOverwrite;
            req.DeadlineUtc = deadlineUtc;
            req.CallerLabel = callerLabel;
            req.ResultFilePath = rfV.StringValue;

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private static bool IsValidMode(string mode)
        {
            return mode == "interactive"
                || mode == "delay"
                || mode == "monitor"
                || mode == "repeat";
        }
    }

    public sealed class CaptureHandoffResult
    {
        public string SchemaVersion;
        public int ProtocolMajor;
        public int ProtocolMinor;
        public string Edition;
        public string RequestId;
        public string CorrelationId;
        public string Status;
        public string Code;
        public string Subcode;
        public string Message;
        public ArtifactReceipt Artifact;

        public CaptureHandoffResult()
        {
            SchemaVersion = "1.0";
            ProtocolMajor = 1;
            ProtocolMinor = 0;
            Status = "completed";
            Code = ErrorCodes.OK;
        }

        public JsonValue ToJson()
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("schemaVersion", JsonValue.FromString(SchemaVersion ?? "1.0"));
            obj.Set("protocolMajor", JsonValue.FromInt(ProtocolMajor));
            obj.Set("protocolMinor", JsonValue.FromInt(ProtocolMinor));
            obj.Set("edition", JsonValue.FromString(Edition ?? ""));
            obj.Set("requestId", JsonValue.FromString(RequestId ?? ""));
            obj.Set("correlationId", JsonValue.FromString(CorrelationId ?? ""));
            obj.Set("status", JsonValue.FromString(Status ?? "error"));
            obj.Set("code", JsonValue.FromString(Code ?? ErrorCodes.INTERNAL_ERROR));
            obj.Set("subcode", Subcode != null ? JsonValue.FromString(Subcode) : JsonValue.Null());
            obj.Set("message", JsonValue.FromString(Message ?? ""));
            obj.Set("artifact", Artifact != null ? Artifact.ToJson() : JsonValue.Null());
            return obj;
        }

        public static bool TryFromJson(
            JsonValue json,
            out CaptureHandoffResult res,
            out string code,
            out string error)
        {
            res = null;
            if (json == null || json.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Capture handoff result must be a JSON object.";
                return false;
            }

            string[] allowedKeys = new string[]
            {
                "schemaVersion", "protocolMajor", "protocolMinor", "edition", "requestId",
                "correlationId", "status", "code", "subcode", "message", "artifact"
            };
            if (!AnnotationPlanParser.EnsureAllowedKeys(json, allowedKeys, "captureHandoffResult", out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            JsonValue sv = json.Get("schemaVersion");
            if (sv == null || sv.Kind != JsonKind.String || !string.Equals(sv.StringValue, "1.0", StringComparison.Ordinal))
            {
                code = ErrorCodes.VERSION_MISMATCH;
                error = "Invalid or unsupported capture handoff result schemaVersion.";
                return false;
            }

            int pMajor, pMinor;
            if (!AnnotationPlanParser.TryGetRequiredBoundedInt(json, "protocolMajor", 0, int.MaxValue, out pMajor, out error)
                || !AnnotationPlanParser.TryGetRequiredBoundedInt(json, "protocolMinor", 0, int.MaxValue, out pMinor, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            JsonValue edV = json.Get("edition");
            JsonValue reqIdV = json.Get("requestId");
            JsonValue corrV = json.Get("correlationId");
            JsonValue statusV = json.Get("status");
            JsonValue codeV = json.Get("code");
            JsonValue subV = json.Get("subcode");
            JsonValue msgV = json.Get("message");

            if (edV == null || edV.Kind != JsonKind.String
                || reqIdV == null || reqIdV.Kind != JsonKind.String
                || statusV == null || statusV.Kind != JsonKind.String || !IsValidStatus(statusV.StringValue)
                || codeV == null || codeV.Kind != JsonKind.String)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Capture handoff result is missing required status/identity fields.";
                return false;
            }

            ArtifactReceipt artifact = null;
            JsonValue artV = json.Get("artifact");
            if (artV != null && artV.Kind != JsonKind.Null)
            {
                if (!ArtifactReceipt.TryFromJson(artV, out artifact, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
            }

            res = new CaptureHandoffResult();
            res.SchemaVersion = "1.0";
            res.ProtocolMajor = pMajor;
            res.ProtocolMinor = pMinor;
            res.Edition = edV.StringValue;
            res.RequestId = reqIdV.StringValue;
            res.CorrelationId = (corrV != null && corrV.Kind == JsonKind.String) ? corrV.StringValue : "";
            res.Status = statusV.StringValue;
            res.Code = codeV.StringValue;
            res.Subcode = (subV != null && subV.Kind == JsonKind.String) ? subV.StringValue : null;
            res.Message = (msgV != null && msgV.Kind == JsonKind.String) ? msgV.StringValue : "";
            res.Artifact = artifact;

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private static bool IsValidStatus(string status)
        {
            return status == "completed"
                || status == "cancelled"
                || status == "denied"
                || status == "busy"
                || status == "error";
        }
    }

    public static class InteractiveHandoff
    {
        public static bool WriteRequestAtomic(
            string path,
            CaptureHandoffRequest request,
            bool allowOverwrite,
            out string error)
        {
            if (request == null)
            {
                error = "Capture handoff request cannot be null.";
                return false;
            }
            string json = StrictJson.Serialize(request.ToJson(), true);
            return PathSafety.AtomicWriteText(path, json, allowOverwrite, out error);
        }

        public static bool ReadRequest(
            string path,
            EditionKind expectedEdition,
            out CaptureHandoffRequest request,
            out string code,
            out string error)
        {
            request = null;

            string fullPath;
            if (!PathSafety.TryResolveLocalPath(path, out fullPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            if (!File.Exists(fullPath))
            {
                code = ErrorCodes.IO_ERROR;
                error = "Capture handoff request file does not exist: " + fullPath;
                return false;
            }

            string text;
            try
            {
                text = File.ReadAllText(fullPath, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Unable to read capture handoff request '" + fullPath + "': " + ex.Message;
                return false;
            }

            JsonValue root;
            try
            {
                root = StrictJson.Parse(text);
            }
            catch (JsonValidationException ex)
            {
                code = ex.ErrorCode ?? ErrorCodes.INVALID_ARGUMENT;
                error = ex.Message;
                return false;
            }

            CaptureHandoffRequest parsed;
            if (!CaptureHandoffRequest.TryFromJson(root, out parsed, out code, out error))
            {
                return false;
            }

            EditionProfile localProfile = EditionProfile.FromKind(expectedEdition);
            if (!ProtocolCompatibility.IsCompatible(
                localProfile.ProtocolMajor,
                localProfile.ProtocolMinor,
                parsed.ProtocolMajor,
                parsed.ProtocolMinor,
                out code,
                out error))
            {
                return false;
            }

            if (!ProtocolCompatibility.EditionMatches(expectedEdition, parsed.Edition, out code, out error))
            {
                return false;
            }

            request = parsed;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static bool WriteResultAtomic(
            string path,
            CaptureHandoffResult result,
            bool allowOverwrite,
            out string error)
        {
            if (result == null)
            {
                error = "Capture handoff result cannot be null.";
                return false;
            }
            string json = StrictJson.Serialize(result.ToJson(), true);
            return PathSafety.AtomicWriteText(path, json, allowOverwrite, out error);
        }

        public static bool WaitForResult(
            string resultPath,
            DateTime deadlineUtc,
            out CaptureHandoffResult result,
            out string code,
            out string error)
        {
            result = null;

            string fullPath;
            if (!PathSafety.TryResolveLocalPath(resultPath, out fullPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            DateTime deadline = deadlineUtc.ToUniversalTime();
            while (true)
            {
                if (File.Exists(fullPath))
                {
                    try
                    {
                        string text = File.ReadAllText(fullPath, new UTF8Encoding(false));
                        if (!string.IsNullOrEmpty(text))
                        {
                            JsonValue root = StrictJson.Parse(text);
                            CaptureHandoffResult parsed;
                            if (CaptureHandoffResult.TryFromJson(root, out parsed, out code, out error))
                            {
                                result = parsed;
                                code = ErrorCodes.OK;
                                error = null;
                                return true;
                            }
                            return false;
                        }
                    }
                    catch (JsonValidationException ex)
                    {
                        code = ex.ErrorCode ?? ErrorCodes.INVALID_ARGUMENT;
                        error = ex.Message;
                        return false;
                    }
                    catch (IOException)
                    {
                        // Transient contention if writer is still closing; retry until deadline
                    }
                }

                if (DateTime.UtcNow >= deadline)
                {
                    code = ErrorCodes.TIMEOUT;
                    error = "Timed out waiting for interactive capture handoff result at '" + fullPath + "'.";
                    return false;
                }

                Thread.Sleep(25);
            }
        }
    }
}
