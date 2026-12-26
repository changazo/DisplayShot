using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DisplayShot.Common
{
    public static class ExitCodes
    {
        public const int Ok = 0;
        public const int InvalidArgument = 2;
        public const int UnsupportedFeature = 3;
        public const int Cancelled = 4;
        public const int ApprovalDenied = 5;
        public const int BusyOrConflict = 6;
        public const int IoError = 7;
        public const int LimitExceeded = 8;
        public const int SessionExpired = 9;
        public const int InternalError = 10;
        public const int VersionOrEditionMismatch = 11;

        public static int FromErrorCode(string errorCode)
        {
            if (string.IsNullOrEmpty(errorCode))
            {
                return InternalError;
            }

            switch (errorCode)
            {
                case ErrorCodes.OK:
                case ErrorCodes.ACCEPTED:
                case ErrorCodes.PENDING:
                    return Ok;

                case ErrorCodes.INVALID_ARGUMENT:
                case ErrorCodes.DUPLICATE_KEY:
                case ErrorCodes.UNKNOWN_COMMAND:
                case ErrorCodes.SCHEMA_VALIDATION_FAILED:
                case ErrorCodes.DUPLICATE_REQUEST_MISMATCH:
                    return InvalidArgument;

                case ErrorCodes.UNSUPPORTED_FEATURE:
                case ErrorCodes.PROTECTED_UNAVAILABLE:
                case ErrorCodes.NOT_IN_EDITION:
                case ErrorCodes.NOT_PROVISIONED:
                case ErrorCodes.UNAVAILABLE_ON_THIS_HOST:
                case ErrorCodes.GUI_NOT_FOUND:
                    return UnsupportedFeature;

                case ErrorCodes.CANCELLED:
                    return Cancelled;

                case ErrorCodes.APPROVAL_REQUIRED:
                case ErrorCodes.APPROVAL_DENIED:
                    return ApprovalDenied;

                case ErrorCodes.BUSY:
                case ErrorCodes.REVISION_CONFLICT:
                case ErrorCodes.INSTANCE_CONFLICT:
                case ErrorCodes.SOURCE_CHANGED:
                case ErrorCodes.TOPOLOGY_CHANGED:
                case ErrorCodes.TARGET_AMBIGUOUS:
                case ErrorCodes.CLIPBOARD_BUSY:
                    return BusyOrConflict;

                case ErrorCodes.IO_ERROR:
                case ErrorCodes.NEEDS_WRITABLE_ROOT:
                case ErrorCodes.PATH_OUT_OF_SCOPE:
                case ErrorCodes.CORRUPT_OR_TRUNCATED_INPUT:
                    return IoError;

                case ErrorCodes.LIMIT_EXCEEDED:
                    return LimitExceeded;

                case ErrorCodes.SESSION_EXPIRED:
                case ErrorCodes.STALE_HANDLE:
                case ErrorCodes.PIN_CLOSED:
                case ErrorCodes.NOT_OWNER:
                    return SessionExpired;

                case ErrorCodes.INTERNAL_ERROR:
                case ErrorCodes.OUTCOME_UNKNOWN:
                case ErrorCodes.TIMEOUT:
                    return InternalError;

                case ErrorCodes.VERSION_MISMATCH:
                case ErrorCodes.EDITION_MISMATCH:
                    return VersionOrEditionMismatch;

                default:
                    return InternalError;
            }
        }
    }

    public static class ErrorCodes
    {
        public const string OK = "OK";
        public const string ACCEPTED = "ACCEPTED";
        public const string PENDING = "PENDING";
        public const string INVALID_ARGUMENT = "INVALID_ARGUMENT";
        public const string UNSUPPORTED_FEATURE = "UNSUPPORTED_FEATURE";
        public const string CANCELLED = "CANCELLED";
        public const string APPROVAL_REQUIRED = "APPROVAL_REQUIRED";
        public const string APPROVAL_DENIED = "APPROVAL_DENIED";
        public const string BUSY = "BUSY";
        public const string REVISION_CONFLICT = "REVISION_CONFLICT";
        public const string INSTANCE_CONFLICT = "INSTANCE_CONFLICT";
        public const string IO_ERROR = "IO_ERROR";
        public const string NEEDS_WRITABLE_ROOT = "NEEDS_WRITABLE_ROOT";
        public const string LIMIT_EXCEEDED = "LIMIT_EXCEEDED";
        public const string SESSION_EXPIRED = "SESSION_EXPIRED";
        public const string STALE_HANDLE = "STALE_HANDLE";
        public const string INTERNAL_ERROR = "INTERNAL_ERROR";
        public const string OUTCOME_UNKNOWN = "OUTCOME_UNKNOWN";
        public const string VERSION_MISMATCH = "VERSION_MISMATCH";
        public const string EDITION_MISMATCH = "EDITION_MISMATCH";

        // Subcodes (exit-codes.json)
        public const string SOURCE_CHANGED = "SOURCE_CHANGED";
        public const string TOPOLOGY_CHANGED = "TOPOLOGY_CHANGED";
        public const string TARGET_AMBIGUOUS = "TARGET_AMBIGUOUS";
        public const string PROTECTED_UNAVAILABLE = "PROTECTED_UNAVAILABLE";
        public const string TIMEOUT = "TIMEOUT";
        public const string CLIPBOARD_BUSY = "CLIPBOARD_BUSY";
        public const string GUI_NOT_FOUND = "GUI_NOT_FOUND";
        public const string PIN_CLOSED = "PIN_CLOSED";
        public const string NOT_OWNER = "NOT_OWNER";
        public const string DUPLICATE_KEY = "DUPLICATE_KEY";
        public const string UNKNOWN_COMMAND = "UNKNOWN_COMMAND";
        public const string SCHEMA_VALIDATION_FAILED = "SCHEMA_VALIDATION_FAILED";
        public const string NOT_IN_EDITION = "NOT_IN_EDITION";
        public const string NOT_PROVISIONED = "NOT_PROVISIONED";
        public const string UNAVAILABLE_ON_THIS_HOST = "UNAVAILABLE_ON_THIS_HOST";
        public const string DUPLICATE_REQUEST_MISMATCH = "DUPLICATE_REQUEST_MISMATCH";
        public const string PATH_OUT_OF_SCOPE = "PATH_OUT_OF_SCOPE";
        public const string CORRUPT_OR_TRUNCATED_INPUT = "CORRUPT_OR_TRUNCATED_INPUT";
    }

    public static class CapabilityStates
    {
        public const string NotInEdition = "not_in_edition";
        public const string UnavailableOnThisHost = "unavailable_on_this_host";
        public const string NotProvisioned = "not_provisioned";
        public const string Available = "available";
        public const string TemporarilyBusy = "temporarily_busy";
        public const string BlockedUnimplemented = "blocked_unimplemented";
    }

    public static class ResourceBudgets
    {
        public const int MaxRequestBytes = 1048576;
        public const int MaxJsonDepth = 32;
        public const int MaxBatchOperations = 500;
        public const int MaxTextLength = 4096;
        public const long MaxCompressedInputBytes = 64L * 1024L * 1024L;
        public const long MaxDecodedPixels = 64000000L;
        public const long MaxDecodedBytes = 256L * 1024L * 1024L;
        public const int DefaultPreviewMaxSide = 1600;
        public const int DefaultLeaseMinutes = 20;
        public const int MaxUndoDepth = 100;
    }

    public sealed class ArtifactReceipt
    {
        public string ArtifactId;
        public string Kind;
        public string MimeType;
        public string Path;
        public int? WidthPx;
        public int? HeightPx;
        public long Bytes;
        public string Sha256;
        public int? DocumentRevision;
        public SourceToOutputTransform Transform;
        public string Ownership;
        public string ExpiresAtUtc;
        public string DisclosureMode;
        public bool Redacted;

        public JsonValue ToJson()
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("artifactId", JsonValue.FromString(ArtifactId));
            obj.Set("kind", JsonValue.FromString(Kind));
            obj.Set("mimeType", JsonValue.FromString(MimeType));
            obj.Set("path", Path != null ? JsonValue.FromString(Path) : JsonValue.Null());
            obj.Set("widthPx", WidthPx.HasValue ? JsonValue.FromInt(WidthPx.Value) : JsonValue.Null());
            obj.Set("heightPx", HeightPx.HasValue ? JsonValue.FromInt(HeightPx.Value) : JsonValue.Null());
            obj.Set("bytes", JsonValue.FromInt(Bytes));
            obj.Set("sha256", JsonValue.FromString(Sha256));
            obj.Set("documentRevision", DocumentRevision.HasValue ? JsonValue.FromInt(DocumentRevision.Value) : JsonValue.Null());
            obj.Set("transform", TransformToJson(Transform));
            obj.Set("ownership", JsonValue.FromString(Ownership));
            obj.Set("expiresAtUtc", ExpiresAtUtc != null ? JsonValue.FromString(ExpiresAtUtc) : JsonValue.Null());
            obj.Set("disclosureMode", JsonValue.FromString(DisclosureMode));
            obj.Set("redacted", JsonValue.FromBool(Redacted));
            return obj;
        }

        public static bool TryFromJson(JsonValue json, out ArtifactReceipt receipt, out string error)
        {
            receipt = null;
            if (json == null || json.Kind != JsonKind.Object)
            {
                error = "Artifact receipt must be a JSON object.";
                return false;
            }

            string artifactId;
            string kind;
            string mimeType;
            string sha256;
            string ownership;
            string disclosureMode;

            if (!TryGetRequiredString(json, "artifactId", out artifactId, out error)
                || !TryGetRequiredString(json, "kind", out kind, out error)
                || !TryGetRequiredString(json, "mimeType", out mimeType, out error)
                || !TryGetRequiredString(json, "sha256", out sha256, out error)
                || !TryGetRequiredString(json, "ownership", out ownership, out error)
                || !TryGetRequiredString(json, "disclosureMode", out disclosureMode, out error))
            {
                return false;
            }

            string path;
            if (!TryGetNullableString(json, "path", out path, out error))
            {
                return false;
            }

            string expiresAtUtc;
            if (!TryGetNullableString(json, "expiresAtUtc", out expiresAtUtc, out error))
            {
                return false;
            }

            int? widthPx;
            if (!TryGetNullableInt(json, "widthPx", out widthPx, out error))
            {
                return false;
            }

            int? heightPx;
            if (!TryGetNullableInt(json, "heightPx", out heightPx, out error))
            {
                return false;
            }

            JsonValue bytesVal = json.Get("bytes");
            long bytes;
            if (bytesVal == null || !bytesVal.AsInt(out bytes) || bytes < 0)
            {
                error = "Artifact receipt field 'bytes' must be a non-negative integer.";
                return false;
            }

            int? docRev;
            if (!TryGetNullableInt(json, "documentRevision", out docRev, out error))
            {
                return false;
            }

            JsonValue redactedVal = json.Get("redacted");
            if (redactedVal == null || redactedVal.Kind != JsonKind.Bool)
            {
                error = "Artifact receipt field 'redacted' must be a boolean.";
                return false;
            }

            SourceToOutputTransform transform = null;
            JsonValue trVal = json.Get("transform");
            if (trVal != null && trVal.Kind != JsonKind.Null)
            {
                if (trVal.Kind != JsonKind.Object)
                {
                    error = "Artifact receipt field 'transform' must be an object or null.";
                    return false;
                }
                long sw, sh, ow, oh;
                JsonValue swV = trVal.Get("sourceWidthPx");
                JsonValue shV = trVal.Get("sourceHeightPx");
                JsonValue owV = trVal.Get("outputWidthPx");
                JsonValue ohV = trVal.Get("outputHeightPx");
                if (swV == null || !swV.AsInt(out sw) || sw < 1
                    || shV == null || !shV.AsInt(out sh) || sh < 1
                    || owV == null || !owV.AsInt(out ow) || ow < 1
                    || ohV == null || !ohV.AsInt(out oh) || oh < 1)
                {
                    error = "Artifact receipt 'transform' has invalid dimensions.";
                    return false;
                }

                double sx = 1.0;
                double sy = 1.0;
                double ox = 0.0;
                double oy = 0.0;
                JsonValue sxV = trVal.Get("scaleX");
                if (sxV != null && sxV.Kind != JsonKind.Null)
                {
                    if (!sxV.AsDouble(out sx) || sx <= 0.0)
                    {
                        error = "Artifact receipt 'transform.scaleX' must be > 0.";
                        return false;
                    }
                }
                JsonValue syV = trVal.Get("scaleY");
                if (syV != null && syV.Kind != JsonKind.Null)
                {
                    if (!syV.AsDouble(out sy) || sy <= 0.0)
                    {
                        error = "Artifact receipt 'transform.scaleY' must be > 0.";
                        return false;
                    }
                }
                JsonValue oxV = trVal.Get("offsetX");
                if (oxV != null && oxV.Kind != JsonKind.Null)
                {
                    long oxl;
                    if (!oxV.AsInt(out oxl))
                    {
                        error = "Artifact receipt 'transform.offsetX' must be an integer.";
                        return false;
                    }
                    ox = (double)oxl;
                }
                JsonValue oyV = trVal.Get("offsetY");
                if (oyV != null && oyV.Kind != JsonKind.Null)
                {
                    long oyl;
                    if (!oyV.AsInt(out oyl))
                    {
                        error = "Artifact receipt 'transform.offsetY' must be an integer.";
                        return false;
                    }
                    oy = (double)oyl;
                }

                transform = new SourceToOutputTransform(ox, oy, sx, sy, (int)sw, (int)sh, (int)ow, (int)oh);
            }

            receipt = new ArtifactReceipt();
            receipt.ArtifactId = artifactId;
            receipt.Kind = kind;
            receipt.MimeType = mimeType;
            receipt.Path = path;
            receipt.WidthPx = widthPx;
            receipt.HeightPx = heightPx;
            receipt.Bytes = bytes;
            receipt.Sha256 = sha256;
            receipt.DocumentRevision = docRev;
            receipt.Transform = transform;
            receipt.Ownership = ownership;
            receipt.ExpiresAtUtc = expiresAtUtc;
            receipt.DisclosureMode = disclosureMode;
            receipt.Redacted = redactedVal.BoolValue;
            error = null;
            return true;
        }

        private static JsonValue TransformToJson(SourceToOutputTransform t)
        {
            if (t == null)
            {
                return JsonValue.Null();
            }

            JsonValue obj = JsonValue.Object();
            obj.Set("sourceWidthPx", JsonValue.FromInt(t.SourceWidth));
            obj.Set("sourceHeightPx", JsonValue.FromInt(t.SourceHeight));
            obj.Set("outputWidthPx", JsonValue.FromInt(t.OutputWidth));
            obj.Set("outputHeightPx", JsonValue.FromInt(t.OutputHeight));
            obj.Set("scaleX", JsonValue.FromDouble(t.ScaleX));
            obj.Set("scaleY", JsonValue.FromDouble(t.ScaleY));
            obj.Set("offsetX", JsonValue.FromInt((long)Math.Round(t.OffsetX)));
            obj.Set("offsetY", JsonValue.FromInt((long)Math.Round(t.OffsetY)));
            return obj;
        }

        private static bool TryGetRequiredString(JsonValue obj, string key, out string val, out string error)
        {
            JsonValue v = obj.Get(key);
            if (v == null || v.Kind != JsonKind.String || v.StringValue.Length == 0)
            {
                val = null;
                error = "Artifact receipt field '" + key + "' must be a non-empty string.";
                return false;
            }
            val = v.StringValue;
            error = null;
            return true;
        }

        private static bool TryGetNullableString(JsonValue obj, string key, out string val, out string error)
        {
            JsonValue v = obj.Get(key);
            if (v == null || v.Kind == JsonKind.Null)
            {
                val = null;
                error = null;
                return true;
            }
            if (v.Kind != JsonKind.String)
            {
                val = null;
                error = "Artifact receipt field '" + key + "' must be a string or null.";
                return false;
            }
            val = v.StringValue;
            error = null;
            return true;
        }

        private static bool TryGetNullableInt(JsonValue obj, string key, out int? val, out string error)
        {
            JsonValue v = obj.Get(key);
            if (v == null || v.Kind == JsonKind.Null)
            {
                val = null;
                error = null;
                return true;
            }
            long l;
            if (!v.AsInt(out l) || l < int.MinValue || l > int.MaxValue)
            {
                val = null;
                error = "Artifact receipt field '" + key + "' must be an integer or null.";
                return false;
            }
            val = (int)l;
            error = null;
            return true;
        }
    }

    public sealed class CommandEnvelope
    {
        public string RequestId;
        public EditionProfile Edition;
        public bool Ok;
        public string Status;
        public string Code;
        public string Subcode;
        public string Message;
        public List<string> Warnings;
        public JsonValue Data;
        public List<ArtifactReceipt> Artifacts;
        public int ExitCode;

        public CommandEnvelope()
        {
            Warnings = new List<string>();
            Artifacts = new List<ArtifactReceipt>();
        }

        public static CommandEnvelope Success(
            string requestId,
            EditionProfile edition,
            string message,
            JsonValue data = null,
            List<ArtifactReceipt> artifacts = null,
            List<string> warnings = null,
            string status = "completed",
            string code = ErrorCodes.OK)
        {
            CommandEnvelope env = new CommandEnvelope();
            env.RequestId = string.IsNullOrEmpty(requestId) ? null : requestId;
            env.Edition = edition ?? EditionProfile.Basic;
            env.Ok = true;
            env.Status = string.IsNullOrEmpty(status) ? "completed" : status;
            env.Code = string.IsNullOrEmpty(code) ? ErrorCodes.OK : code;
            env.Subcode = null;
            env.Message = message ?? "";
            env.Warnings = warnings != null ? new List<string>(warnings) : new List<string>();
            env.Data = data;
            env.Artifacts = artifacts != null ? new List<ArtifactReceipt>(artifacts) : new List<ArtifactReceipt>();
            env.ExitCode = ExitCodes.Ok;
            return env;
        }

        public static CommandEnvelope Error(
            string requestId,
            EditionProfile edition,
            string code,
            string subcode,
            string message,
            int exitCode = -1,
            List<string> warnings = null)
        {
            string effectiveCode = string.IsNullOrEmpty(code) ? ErrorCodes.INTERNAL_ERROR : code;
            CommandEnvelope env = new CommandEnvelope();
            env.RequestId = string.IsNullOrEmpty(requestId) ? null : requestId;
            env.Edition = edition ?? EditionProfile.Basic;
            env.Ok = false;
            env.Status = "error";
            env.Code = effectiveCode;
            env.Subcode = string.IsNullOrEmpty(subcode) ? null : subcode;
            env.Message = message ?? "";
            env.Warnings = warnings != null ? new List<string>(warnings) : new List<string>();
            env.Data = null;
            env.Artifacts = new List<ArtifactReceipt>();
            env.ExitCode = exitCode >= 0 ? exitCode : ExitCodes.FromErrorCode(effectiveCode);
            return env;
        }

        public JsonValue ToJson()
        {
            EditionProfile ed = Edition ?? EditionProfile.Basic;
            JsonValue obj = JsonValue.Object();
            obj.Set("schemaVersion", JsonValue.FromString("1.0"));
            obj.Set("requestId", RequestId != null ? JsonValue.FromString(RequestId) : JsonValue.Null());
            obj.Set("edition", JsonValue.FromString(ed.Id));
            obj.Set("appVersion", JsonValue.FromString(ed.AppVersion));
            obj.Set("protocolVersion", JsonValue.FromString(ed.ProtocolVersion));
            obj.Set("ok", JsonValue.FromBool(Ok));
            obj.Set("status", JsonValue.FromString(Status ?? (Ok ? "completed" : "error")));
            obj.Set("code", JsonValue.FromString(Code ?? (Ok ? ErrorCodes.OK : ErrorCodes.INTERNAL_ERROR)));
            obj.Set("subcode", Subcode != null ? JsonValue.FromString(Subcode) : JsonValue.Null());
            obj.Set("message", JsonValue.FromString(Message ?? ""));

            JsonValue warnArr = JsonValue.Array();
            if (Warnings != null)
            {
                for (int i = 0; i < Warnings.Count; i++)
                {
                    warnArr.Add(JsonValue.FromString(Warnings[i] ?? ""));
                }
            }
            obj.Set("warnings", warnArr);

            obj.Set("data", Data != null ? Data : JsonValue.Null());

            JsonValue artArr = JsonValue.Array();
            if (Artifacts != null)
            {
                for (int i = 0; i < Artifacts.Count; i++)
                {
                    if (Artifacts[i] != null)
                    {
                        artArr.Add(Artifacts[i].ToJson());
                    }
                }
            }
            obj.Set("artifacts", artArr);
            return obj;
        }
    }

    public static class CryptoHash
    {
        public static string Sha256Hex(byte[] data)
        {
            if (data == null)
            {
                throw new ArgumentNullException("data");
            }
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(data);
                return ToLowerHex(hash);
            }
        }

        public static string Sha256FileHex(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("File path cannot be empty.", "path");
            }
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(fs);
                return ToLowerHex(hash);
            }
        }

        private static string ToLowerHex(byte[] bytes)
        {
            StringBuilder sb = new StringBuilder(bytes.Length * 2);
            for (int i = 0; i < bytes.Length; i++)
            {
                sb.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }
}
