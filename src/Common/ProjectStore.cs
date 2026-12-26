using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;

namespace DisplayShot.Common
{
    public sealed class ProjectManifest
    {
        public const int MaxIdempotencyEntries = 64;

        public string SchemaVersion;
        public string ProjectId;
        public string Edition;
        public int Revision;
        public string CoordinateSpace;
        public string CreatedAtUtc;
        public string UpdatedAtUtc;
        public string SourceRelativePath;
        public string SourceSha256;
        public int SourceWidthPx;
        public int SourceHeightPx;
        public bool SourceSensitive;
        public string SourceMimeType;
        public long SourceBytes;
        public List<AnnotationObject> Objects;
        public List<List<AnnotationObject>> UndoStack;
        public List<List<AnnotationObject>> RedoStack;
        public Dictionary<string, string> IdempotencyLog;
        internal List<string> IdempotencyOrder;

        public ProjectManifest()
        {
            SchemaVersion = "1.0";
            CoordinateSpace = AnnotationPlanParser.ExpectedCoordinateSpace;
            Objects = new List<AnnotationObject>();
            UndoStack = new List<List<AnnotationObject>>();
            RedoStack = new List<List<AnnotationObject>>();
            IdempotencyLog = new Dictionary<string, string>(StringComparer.Ordinal);
            IdempotencyOrder = new List<string>();
        }
    }

    public static class ProjectStore
    {
        public static bool Create(
            string workspaceRoot,
            string projectPath,
            string sourceImagePath,
            EditionKind edition,
            bool sensitive,
            bool allowOverwrite,
            out ProjectManifest manifest,
            out string code,
            out string error)
        {
            manifest = null;

            string resolvedWorkspace;
            if (!PathSafety.TryResolveLocalPath(workspaceRoot, out resolvedWorkspace, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            string resolvedProjectPath;
            if (!PathSafety.TryValidateWithinRoot(resolvedWorkspace, projectPath, out resolvedProjectPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            string resolvedSourcePath;
            if (!PathSafety.TryValidateWithinRoot(resolvedWorkspace, sourceImagePath, out resolvedSourcePath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            ImageHeaderInfo header;
            if (!ImageFileCodec.TryInspectHeader(resolvedSourcePath, out header, out code, out error))
            {
                return false;
            }

            string sha256;
            try
            {
                sha256 = CryptoHash.Sha256FileHex(resolvedSourcePath);
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Unable to hash source image '" + resolvedSourcePath + "': " + ex.Message;
                return false;
            }

            string relSource = ComputeRelativePath(resolvedWorkspace, resolvedSourcePath);
            string nowUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

            ProjectManifest m = new ProjectManifest();
            m.SchemaVersion = "1.0";
            m.ProjectId = "proj_" + Guid.NewGuid().ToString("N").Substring(0, 16);
            m.Edition = EditionProfile.FromKind(edition).Id;
            m.Revision = 0;
            m.CoordinateSpace = AnnotationPlanParser.ExpectedCoordinateSpace;
            m.CreatedAtUtc = nowUtc;
            m.UpdatedAtUtc = nowUtc;
            m.SourceRelativePath = relSource;
            m.SourceSha256 = sha256;
            m.SourceWidthPx = header.WidthPx;
            m.SourceHeightPx = header.HeightPx;
            m.SourceSensitive = sensitive;
            m.SourceMimeType = header.MimeType;
            m.SourceBytes = header.FileBytes;

            if (!SaveAtomic(resolvedProjectPath, m, allowOverwrite, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            manifest = m;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static bool LoadAndVerify(
            string workspaceRoot,
            string projectPath,
            EditionKind expectedEdition,
            bool verifySourceHash,
            out ProjectManifest manifest,
            out string resolvedSourcePath,
            out string code,
            out string error)
        {
            manifest = null;
            resolvedSourcePath = null;

            string resolvedWorkspace;
            if (!PathSafety.TryResolveLocalPath(workspaceRoot, out resolvedWorkspace, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            string resolvedProjectPath;
            if (!PathSafety.TryValidateWithinRoot(resolvedWorkspace, projectPath, out resolvedProjectPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            if (!File.Exists(resolvedProjectPath))
            {
                code = ErrorCodes.IO_ERROR;
                error = "Project manifest file does not exist: " + resolvedProjectPath;
                return false;
            }

            string jsonText;
            try
            {
                FileInfo fi = new FileInfo(resolvedProjectPath);
                if (fi.Length > ResourceBudgets.MaxRequestBytes)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = "Project manifest exceeds maximum JSON size limit.";
                    return false;
                }
                jsonText = File.ReadAllText(resolvedProjectPath, new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Unable to read project manifest '" + resolvedProjectPath + "': " + ex.Message;
                return false;
            }

            JsonValue root;
            try
            {
                root = StrictJson.Parse(jsonText);
            }
            catch (JsonValidationException ex)
            {
                code = ex.ErrorCode ?? ErrorCodes.INVALID_ARGUMENT;
                error = ex.Message;
                return false;
            }

            if (root.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Project manifest root must be a JSON object.";
                return false;
            }

            string[] allowedRootKeys = new string[]
            {
                "schemaVersion", "projectId", "edition", "revision", "coordinateSpace",
                "createdAtUtc", "updatedAtUtc", "source", "objects", "undoStack", "redoStack"
            };
            if (!AnnotationPlanParser.EnsureAllowedKeys(root, allowedRootKeys, "projectManifest", out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            JsonValue verVal = root.Get("schemaVersion");
            if (verVal == null || verVal.Kind != JsonKind.String)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Project manifest requires string 'schemaVersion'.";
                return false;
            }
            if (!string.Equals(verVal.StringValue, "1.0", StringComparison.Ordinal))
            {
                code = ErrorCodes.VERSION_MISMATCH;
                error = "Unsupported project manifest schemaVersion '" + verVal.StringValue + "'. Expected '1.0'.";
                return false;
            }

            JsonValue pidVal = root.Get("projectId");
            if (pidVal == null || pidVal.Kind != JsonKind.String || pidVal.StringValue.Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Project manifest requires non-empty string 'projectId'.";
                return false;
            }

            JsonValue edVal = root.Get("edition");
            EditionProfile manifestEdition;
            if (edVal == null || edVal.Kind != JsonKind.String || !EditionProfile.TryFromId(edVal.StringValue, out manifestEdition))
            {
                code = ErrorCodes.EDITION_MISMATCH;
                error = "Project manifest has invalid or unrecognized 'edition'.";
                return false;
            }

            int revision;
            if (!AnnotationPlanParser.TryGetRequiredBoundedInt(root, "revision", 0, int.MaxValue, out revision, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            JsonValue csVal = root.Get("coordinateSpace");
            if (csVal == null || csVal.Kind != JsonKind.String
                || !string.Equals(csVal.StringValue, AnnotationPlanParser.ExpectedCoordinateSpace, StringComparison.Ordinal))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Project manifest 'coordinateSpace' must be '" + AnnotationPlanParser.ExpectedCoordinateSpace + "'.";
                return false;
            }

            JsonValue srcVal = root.Get("source");
            if (srcVal == null || srcVal.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Project manifest requires object 'source'.";
                return false;
            }
            if (!AnnotationPlanParser.EnsureAllowedKeys(srcVal, new string[] { "path", "sha256", "widthPx", "heightPx", "sensitive", "mimeType", "bytes" }, "source", out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            JsonValue srcPathVal = srcVal.Get("path");
            JsonValue srcShaVal = srcVal.Get("sha256");
            JsonValue srcSensVal = srcVal.Get("sensitive");
            int srcW, srcH;
            if (srcPathVal == null || srcPathVal.Kind != JsonKind.String || srcPathVal.StringValue.Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Project source requires non-empty string 'path'.";
                return false;
            }
            if (srcShaVal == null || srcShaVal.Kind != JsonKind.String || srcShaVal.StringValue.Length != 64)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Project source requires 64-character hex 'sha256'.";
                return false;
            }
            if (!AnnotationPlanParser.TryGetRequiredBoundedInt(srcVal, "widthPx", 1, int.MaxValue, out srcW, out error)
                || !AnnotationPlanParser.TryGetRequiredBoundedInt(srcVal, "heightPx", 1, int.MaxValue, out srcH, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }
            if (srcSensVal == null || srcSensVal.Kind != JsonKind.Bool)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Project source requires boolean 'sensitive'.";
                return false;
            }

            // Validate source path strictly inside workspaceRoot
            if (!TryResolveSourceWithinWorkspace(resolvedWorkspace, resolvedProjectPath, srcPathVal.StringValue, out resolvedSourcePath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            if (verifySourceHash)
            {
                if (!File.Exists(resolvedSourcePath))
                {
                    code = ErrorCodes.IO_ERROR;
                    error = "Project source image does not exist: " + resolvedSourcePath;
                    return false;
                }

                ImageHeaderInfo srcHeader;
                if (!ImageFileCodec.TryInspectHeader(resolvedSourcePath, out srcHeader, out code, out error))
                {
                    return false;
                }

                string actualSha256;
                try
                {
                    actualSha256 = CryptoHash.Sha256FileHex(resolvedSourcePath);
                }
                catch (Exception ex)
                {
                    code = ErrorCodes.IO_ERROR;
                    error = "Unable to hash project source image: " + ex.Message;
                    return false;
                }

                if (!string.Equals(actualSha256, srcShaVal.StringValue, StringComparison.OrdinalIgnoreCase)
                    || srcHeader.WidthPx != srcW
                    || srcHeader.HeightPx != srcH)
                {
                    code = ErrorCodes.SOURCE_CHANGED;
                    error = "Source image has changed since project creation (SHA-256 or dimensions mismatch).";
                    return false;
                }
            }

            ProjectManifest m = new ProjectManifest();
            m.SchemaVersion = "1.0";
            m.ProjectId = pidVal.StringValue;
            m.Edition = manifestEdition.Id;
            m.Revision = revision;
            m.CoordinateSpace = AnnotationPlanParser.ExpectedCoordinateSpace;
            JsonValue createdVal = root.Get("createdAtUtc");
            if (createdVal != null && createdVal.Kind == JsonKind.String) m.CreatedAtUtc = createdVal.StringValue;
            JsonValue updatedVal = root.Get("updatedAtUtc");
            if (updatedVal != null && updatedVal.Kind == JsonKind.String) m.UpdatedAtUtc = updatedVal.StringValue;

            m.SourceRelativePath = srcPathVal.StringValue;
            m.SourceSha256 = srcShaVal.StringValue.ToLowerInvariant();
            m.SourceWidthPx = srcW;
            m.SourceHeightPx = srcH;
            m.SourceSensitive = srcSensVal.BoolValue;
            JsonValue mimeVal = srcVal.Get("mimeType");
            if (mimeVal != null && mimeVal.Kind == JsonKind.String) m.SourceMimeType = mimeVal.StringValue;
            JsonValue bytesVal = srcVal.Get("bytes");
            long srcBytes;
            if (bytesVal != null && bytesVal.AsInt(out srcBytes) && srcBytes >= 0) m.SourceBytes = srcBytes;

            // Parse objects (validates Basic compatibility against expectedEdition)
            JsonValue objsVal = root.Get("objects");
            if (objsVal == null || objsVal.Kind != JsonKind.Array)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Project manifest requires array 'objects'.";
                return false;
            }
            if (objsVal.ArrayValue.Count > ResourceBudgets.MaxBatchOperations)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Project object count exceeds maximum allowed.";
                return false;
            }
            for (int i = 0; i < objsVal.ArrayValue.Count; i++)
            {
                AnnotationObject obj;
                if (!AnnotationObject.FromJson(objsVal.ArrayValue[i], expectedEdition, srcW, srcH, true, out obj, out code, out error))
                {
                    return false;
                }
                m.Objects.Add(obj);
            }

            // Parse undoStack & redoStack
            if (!TryParseHistoryStack(root.Get("undoStack"), "undoStack", expectedEdition, srcW, srcH, m.UndoStack, out code, out error))
            {
                return false;
            }
            if (!TryParseHistoryStack(root.Get("redoStack"), "redoStack", expectedEdition, srcW, srcH, m.RedoStack, out code, out error))
            {
                return false;
            }

            LoadIdempotencySidecar(resolvedProjectPath, m);

            manifest = m;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static bool ApplyOperations(
            string workspaceRoot,
            string projectPath,
            EditionKind edition,
            int expectedRevision,
            string requestId,
            JsonValue operationsArray,
            out ProjectManifest updated,
            out List<string> affectedIds,
            out bool replayedIdempotent,
            out string code,
            out string error)
        {
            updated = null;
            affectedIds = new List<string>();
            replayedIdempotent = false;

            string resolvedWorkspace;
            if (!PathSafety.TryResolveLocalPath(workspaceRoot, out resolvedWorkspace, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }
            string resolvedProjectPath;
            if (!PathSafety.TryValidateWithinRoot(resolvedWorkspace, projectPath, out resolvedProjectPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            ProjectManifest manifest;
            string resolvedSourcePath;
            if (!LoadAndVerify(resolvedWorkspace, resolvedProjectPath, edition, true, out manifest, out resolvedSourcePath, out code, out error))
            {
                return false;
            }

            if (operationsArray == null || operationsArray.Kind != JsonKind.Array)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Operations payload must be a JSON array.";
                return false;
            }
            if (operationsArray.ArrayValue.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Operations array cannot be empty.";
                return false;
            }
            if (operationsArray.ArrayValue.Count > ResourceBudgets.MaxBatchOperations)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Batch operations count exceeds maximum allowed " + ResourceBudgets.MaxBatchOperations.ToString(CultureInfo.InvariantCulture) + ".";
                return false;
            }

            string payloadCanon = expectedRevision.ToString(CultureInfo.InvariantCulture) + ":" + StrictJson.Serialize(operationsArray, false);
            string payloadHash = CryptoHash.Sha256Hex(Encoding.UTF8.GetBytes(payloadCanon));

            if (!string.IsNullOrEmpty(requestId))
            {
                string existingEntry;
                if (manifest.IdempotencyLog.TryGetValue(requestId, out existingEntry))
                {
                    string[] parts = existingEntry.Split('|');
                    string loggedHash = parts.Length > 0 ? parts[0] : "";
                    if (!string.Equals(loggedHash, payloadHash, StringComparison.Ordinal))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "Duplicate requestId '" + requestId + "' was reused with a different payload.";
                        return false;
                    }
                    if (parts.Length >= 3 && parts[2].Length > 0)
                    {
                        string[] ids = parts[2].Split(',');
                        for (int i = 0; i < ids.Length; i++)
                        {
                            if (ids[i].Length > 0)
                            {
                                affectedIds.Add(ids[i]);
                            }
                        }
                    }
                    replayedIdempotent = true;
                    updated = manifest;
                    code = ErrorCodes.OK;
                    error = null;
                    return true;
                }
            }

            if (manifest.Revision != expectedRevision)
            {
                code = ErrorCodes.REVISION_CONFLICT;
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Expected project revision {0}, but current revision is {1}.",
                    expectedRevision,
                    manifest.Revision);
                return false;
            }

            // Stage mutations on a deep clone so zero partial batches occur
            List<AnnotationObject> preSnapshot = CloneObjectList(manifest.Objects);
            List<AnnotationObject> working = CloneObjectList(manifest.Objects);
            List<string> stagedAffected = new List<string>();

            for (int i = 0; i < operationsArray.ArrayValue.Count; i++)
            {
                JsonValue opItem = operationsArray.ArrayValue[i];
                if (opItem == null || opItem.Kind != JsonKind.Object)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Operation at index " + i.ToString(CultureInfo.InvariantCulture) + " must be a JSON object.";
                    return false;
                }

                JsonValue opNameVal = opItem.Get("op");
                if (opNameVal == null || opNameVal.Kind != JsonKind.String)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Operation at index " + i.ToString(CultureInfo.InvariantCulture) + " requires string 'op'.";
                    return false;
                }

                string opName = opNameVal.StringValue;
                if (opName == "add")
                {
                    if (working.Count >= ResourceBudgets.MaxBatchOperations)
                    {
                        code = ErrorCodes.LIMIT_EXCEEDED;
                        error = "Project object count limit reached (" + ResourceBudgets.MaxBatchOperations.ToString(CultureInfo.InvariantCulture) + ").";
                        return false;
                    }
                    JsonValue objJson = opItem.Get("object");
                    AnnotationObject parsedObj;
                    if (!AnnotationObject.FromJson(objJson, edition, manifest.SourceWidthPx, manifest.SourceHeightPx, false, out parsedObj, out code, out error))
                    {
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] add: " + error;
                        return false;
                    }
                    if (string.IsNullOrEmpty(parsedObj.Id))
                    {
                        parsedObj.Id = "obj_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                    }
                    if (FindObjectIndexById(working, parsedObj.Id) >= 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] add: Object id '" + parsedObj.Id + "' already exists.";
                        return false;
                    }
                    working.Add(parsedObj);
                    stagedAffected.Add(parsedObj.Id);
                }
                else if (opName == "update")
                {
                    JsonValue idVal = opItem.Get("id");
                    if (idVal == null || idVal.Kind != JsonKind.String || idVal.StringValue.Length == 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] update: Requires non-empty string 'id'.";
                        return false;
                    }
                    int idx = FindObjectIndexById(working, idVal.StringValue);
                    if (idx < 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] update: Object id '" + idVal.StringValue + "' not found.";
                        return false;
                    }
                    JsonValue objJson = opItem.Get("object");
                    AnnotationObject parsedObj;
                    if (!AnnotationObject.FromJson(objJson, edition, manifest.SourceWidthPx, manifest.SourceHeightPx, false, out parsedObj, out code, out error))
                    {
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] update: " + error;
                        return false;
                    }
                    if (!string.IsNullOrEmpty(parsedObj.Id) && !string.Equals(parsedObj.Id, idVal.StringValue, StringComparison.Ordinal))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] update: object.id does not match target 'id'.";
                        return false;
                    }
                    parsedObj.Id = idVal.StringValue;
                    working[idx] = parsedObj;
                    stagedAffected.Add(parsedObj.Id);
                }
                else if (opName == "delete")
                {
                    JsonValue idVal = opItem.Get("id");
                    if (idVal == null || idVal.Kind != JsonKind.String || idVal.StringValue.Length == 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] delete: Requires non-empty string 'id'.";
                        return false;
                    }
                    int idx = FindObjectIndexById(working, idVal.StringValue);
                    if (idx < 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] delete: Object id '" + idVal.StringValue + "' not found.";
                        return false;
                    }
                    working.RemoveAt(idx);
                    stagedAffected.Add(idVal.StringValue);
                }
                else if (opName == "clear")
                {
                    for (int k = 0; k < working.Count; k++)
                    {
                        stagedAffected.Add(working[k].Id);
                    }
                    working.Clear();
                }
                else if (opName == "duplicate")
                {
                    if (working.Count >= ResourceBudgets.MaxBatchOperations)
                    {
                        code = ErrorCodes.LIMIT_EXCEEDED;
                        error = "Project object count limit reached (" + ResourceBudgets.MaxBatchOperations.ToString(CultureInfo.InvariantCulture) + ").";
                        return false;
                    }
                    JsonValue idVal = opItem.Get("id");
                    if (idVal == null || idVal.Kind != JsonKind.String || idVal.StringValue.Length == 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] duplicate: Requires non-empty string 'id'.";
                        return false;
                    }
                    int idx = FindObjectIndexById(working, idVal.StringValue);
                    if (idx < 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] duplicate: Object id '" + idVal.StringValue + "' not found.";
                        return false;
                    }

                    int offsetX = 16;
                    int offsetY = 16;
                    JsonValue oxVal = opItem.Get("offsetX");
                    if (oxVal != null)
                    {
                        if (!AnnotationPlanParser.TryGetBoundedInt(oxVal, "offsetX", -manifest.SourceWidthPx, manifest.SourceWidthPx, out offsetX, out error))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            return false;
                        }
                    }
                    JsonValue oyVal = opItem.Get("offsetY");
                    if (oyVal != null)
                    {
                        if (!AnnotationPlanParser.TryGetBoundedInt(oyVal, "offsetY", -manifest.SourceHeightPx, manifest.SourceHeightPx, out offsetY, out error))
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            return false;
                        }
                    }

                    string newId = null;
                    JsonValue newIdVal = opItem.Get("newId");
                    if (newIdVal != null && newIdVal.Kind != JsonKind.Null)
                    {
                        if (newIdVal.Kind != JsonKind.String || newIdVal.StringValue.Length < 1 || newIdVal.StringValue.Length > 128)
                        {
                            code = ErrorCodes.INVALID_ARGUMENT;
                            error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] duplicate: 'newId' must be a non-empty string.";
                            return false;
                        }
                        newId = newIdVal.StringValue;
                    }
                    else
                    {
                        newId = "obj_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                    }

                    if (FindObjectIndexById(working, newId) >= 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] duplicate: Target id '" + newId + "' already exists.";
                        return false;
                    }

                    AnnotationObject dup = working[idx].Clone();
                    dup.Id = newId;
                    OffsetAnnotationObject(dup, offsetX, offsetY);
                    if (dup.Kind == AnnotationKind.Step && dup.StepNumber < 999)
                    {
                        dup.StepNumber++;
                    }

                    AnnotationObject validatedDup;
                    if (!AnnotationObject.FromJson(dup.ToJson(), edition, manifest.SourceWidthPx, manifest.SourceHeightPx, true, out validatedDup, out code, out error))
                    {
                        error = "op[" + i.ToString(CultureInfo.InvariantCulture) + "] duplicate out of bounds: " + error;
                        return false;
                    }

                    working.Add(validatedDup);
                    stagedAffected.Add(validatedDup.Id);
                }
                else
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Unknown project operation '" + opName + "'. Supported: add, update, delete, clear, duplicate.";
                    return false;
                }
            }

            // Commit transaction
            if (manifest.UndoStack.Count >= ResourceBudgets.MaxUndoDepth)
            {
                manifest.UndoStack.RemoveAt(0);
            }
            manifest.UndoStack.Add(preSnapshot);
            manifest.RedoStack.Clear();
            manifest.Objects = working;
            manifest.Revision = manifest.Revision + 1;
            manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

            if (!string.IsNullOrEmpty(requestId))
            {
                string logVal = payloadHash + "|" + manifest.Revision.ToString(CultureInfo.InvariantCulture)
                    + "|" + string.Join(",", stagedAffected.ToArray());
                RecordIdempotency(manifest, requestId, logVal);
            }

            if (!SaveAtomic(resolvedProjectPath, manifest, true, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            affectedIds = stagedAffected;
            updated = manifest;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static bool Undo(
            string workspaceRoot,
            string projectPath,
            EditionKind edition,
            int expectedRevision,
            out ProjectManifest updated,
            out string code,
            out string error)
        {
            updated = null;

            string resolvedWorkspace;
            if (!PathSafety.TryResolveLocalPath(workspaceRoot, out resolvedWorkspace, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }
            string resolvedProjectPath;
            if (!PathSafety.TryValidateWithinRoot(resolvedWorkspace, projectPath, out resolvedProjectPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            ProjectManifest manifest;
            string resolvedSourcePath;
            if (!LoadAndVerify(resolvedWorkspace, resolvedProjectPath, edition, true, out manifest, out resolvedSourcePath, out code, out error))
            {
                return false;
            }

            if (manifest.Revision != expectedRevision)
            {
                code = ErrorCodes.REVISION_CONFLICT;
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Expected project revision {0}, but current revision is {1}.",
                    expectedRevision,
                    manifest.Revision);
                return false;
            }

            if (manifest.UndoStack.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Nothing to undo in project history.";
                return false;
            }

            List<AnnotationObject> prevSnapshot = manifest.UndoStack[manifest.UndoStack.Count - 1];
            manifest.UndoStack.RemoveAt(manifest.UndoStack.Count - 1);

            if (manifest.RedoStack.Count >= ResourceBudgets.MaxUndoDepth)
            {
                manifest.RedoStack.RemoveAt(0);
            }
            manifest.RedoStack.Add(CloneObjectList(manifest.Objects));

            manifest.Objects = CloneObjectList(prevSnapshot);
            manifest.Revision = manifest.Revision + 1;
            manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

            if (!SaveAtomic(resolvedProjectPath, manifest, true, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            updated = manifest;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static bool Redo(
            string workspaceRoot,
            string projectPath,
            EditionKind edition,
            int expectedRevision,
            out ProjectManifest updated,
            out string code,
            out string error)
        {
            updated = null;

            string resolvedWorkspace;
            if (!PathSafety.TryResolveLocalPath(workspaceRoot, out resolvedWorkspace, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }
            string resolvedProjectPath;
            if (!PathSafety.TryValidateWithinRoot(resolvedWorkspace, projectPath, out resolvedProjectPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            ProjectManifest manifest;
            string resolvedSourcePath;
            if (!LoadAndVerify(resolvedWorkspace, resolvedProjectPath, edition, true, out manifest, out resolvedSourcePath, out code, out error))
            {
                return false;
            }

            if (manifest.Revision != expectedRevision)
            {
                code = ErrorCodes.REVISION_CONFLICT;
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Expected project revision {0}, but current revision is {1}.",
                    expectedRevision,
                    manifest.Revision);
                return false;
            }

            if (manifest.RedoStack.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Nothing to redo in project history.";
                return false;
            }

            List<AnnotationObject> nextSnapshot = manifest.RedoStack[manifest.RedoStack.Count - 1];
            manifest.RedoStack.RemoveAt(manifest.RedoStack.Count - 1);

            if (manifest.UndoStack.Count >= ResourceBudgets.MaxUndoDepth)
            {
                manifest.UndoStack.RemoveAt(0);
            }
            manifest.UndoStack.Add(CloneObjectList(manifest.Objects));

            manifest.Objects = CloneObjectList(nextSnapshot);
            manifest.Revision = manifest.Revision + 1;
            manifest.UpdatedAtUtc = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

            if (!SaveAtomic(resolvedProjectPath, manifest, true, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            updated = manifest;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static bool SaveAtomic(string projectPath, ProjectManifest manifest, bool allowOverwrite, out string error)
        {
            if (manifest == null)
            {
                error = "Project manifest cannot be null.";
                return false;
            }

            string fullPath;
            if (!PathSafety.TryResolveLocalPath(projectPath, out fullPath, out error))
            {
                return false;
            }

            JsonValue root = JsonValue.Object();
            root.Set("schemaVersion", JsonValue.FromString(manifest.SchemaVersion ?? "1.0"));
            root.Set("projectId", JsonValue.FromString(manifest.ProjectId));
            root.Set("edition", JsonValue.FromString(manifest.Edition));
            root.Set("revision", JsonValue.FromInt(manifest.Revision));
            root.Set("coordinateSpace", JsonValue.FromString(manifest.CoordinateSpace ?? AnnotationPlanParser.ExpectedCoordinateSpace));
            if (!string.IsNullOrEmpty(manifest.CreatedAtUtc))
            {
                root.Set("createdAtUtc", JsonValue.FromString(manifest.CreatedAtUtc));
            }
            if (!string.IsNullOrEmpty(manifest.UpdatedAtUtc))
            {
                root.Set("updatedAtUtc", JsonValue.FromString(manifest.UpdatedAtUtc));
            }

            JsonValue srcObj = JsonValue.Object();
            srcObj.Set("path", JsonValue.FromString(manifest.SourceRelativePath));
            srcObj.Set("sha256", JsonValue.FromString(manifest.SourceSha256));
            srcObj.Set("widthPx", JsonValue.FromInt(manifest.SourceWidthPx));
            srcObj.Set("heightPx", JsonValue.FromInt(manifest.SourceHeightPx));
            srcObj.Set("sensitive", JsonValue.FromBool(manifest.SourceSensitive));
            if (!string.IsNullOrEmpty(manifest.SourceMimeType))
            {
                srcObj.Set("mimeType", JsonValue.FromString(manifest.SourceMimeType));
            }
            if (manifest.SourceBytes > 0)
            {
                srcObj.Set("bytes", JsonValue.FromInt(manifest.SourceBytes));
            }
            root.Set("source", srcObj);

            JsonValue objsArr = JsonValue.Array();
            if (manifest.Objects != null)
            {
                for (int i = 0; i < manifest.Objects.Count; i++)
                {
                    objsArr.Add(manifest.Objects[i].ToJson());
                }
            }
            root.Set("objects", objsArr);

            root.Set("undoStack", SerializeHistoryStack(manifest.UndoStack, manifest.Objects, manifest.Revision));
            root.Set("redoStack", SerializeHistoryStack(manifest.RedoStack, manifest.Objects, manifest.Revision));

            string serialized = StrictJson.Serialize(root, true);
            if (!PathSafety.AtomicWriteText(fullPath, serialized, allowOverwrite, out error))
            {
                return false;
            }

            if (!SaveIdempotencySidecar(fullPath, manifest, out error))
            {
                return false;
            }

            error = null;
            return true;
        }

        private static JsonValue SerializeHistoryStack(List<List<AnnotationObject>> stack, List<AnnotationObject> currentObjects, int currentRevision)
        {
            JsonValue arr = JsonValue.Array();
            if (stack == null)
            {
                return arr;
            }

            int start = Math.Max(0, stack.Count - ResourceBudgets.MaxUndoDepth);
            for (int i = start; i < stack.Count; i++)
            {
                List<AnnotationObject> snapshot = stack[i] ?? new List<AnnotationObject>();
                List<AnnotationObject> afterSnapshot = (i + 1 < stack.Count)
                    ? (stack[i + 1] ?? new List<AnnotationObject>())
                    : (currentObjects ?? new List<AnnotationObject>());

                JsonValue tx = JsonValue.Object();
                tx.Set("revision", JsonValue.FromInt(currentRevision));
                tx.Set("op", JsonValue.FromString("batch"));

                JsonValue targetIds = JsonValue.Array();
                List<string> collected = CollectChangedObjectIds(snapshot, afterSnapshot);
                if (collected.Count == 0)
                {
                    targetIds.Add(JsonValue.FromString("_empty"));
                }
                else
                {
                    for (int j = 0; j < collected.Count; j++)
                    {
                        targetIds.Add(JsonValue.FromString(collected[j]));
                    }
                }
                tx.Set("targetIds", targetIds);

                JsonValue beforeArr = JsonValue.Array();
                for (int j = 0; j < snapshot.Count; j++)
                {
                    beforeArr.Add(snapshot[j].ToJson());
                }
                tx.Set("before", beforeArr);
                tx.Set("after", JsonValue.Null());
                arr.Add(tx);
            }
            return arr;
        }

        private static List<string> CollectChangedObjectIds(List<AnnotationObject> before, List<AnnotationObject> after)
        {
            List<string> ids = new List<string>();
            Dictionary<string, string> beforeMap = new Dictionary<string, string>(StringComparer.Ordinal);
            if (before != null)
            {
                for (int i = 0; i < before.Count; i++)
                {
                    string id = before[i].Id ?? ("_idx_" + i.ToString(CultureInfo.InvariantCulture));
                    beforeMap[id] = StrictJson.Serialize(before[i].ToJson(), false);
                }
            }
            Dictionary<string, string> afterMap = new Dictionary<string, string>(StringComparer.Ordinal);
            if (after != null)
            {
                for (int i = 0; i < after.Count; i++)
                {
                    string id = after[i].Id ?? ("_idx_" + i.ToString(CultureInfo.InvariantCulture));
                    string ser = StrictJson.Serialize(after[i].ToJson(), false);
                    afterMap[id] = ser;
                    string prev;
                    if (!beforeMap.TryGetValue(id, out prev) || !string.Equals(prev, ser, StringComparison.Ordinal))
                    {
                        ids.Add(id);
                    }
                }
            }
            if (before != null)
            {
                for (int i = 0; i < before.Count; i++)
                {
                    string id = before[i].Id ?? ("_idx_" + i.ToString(CultureInfo.InvariantCulture));
                    if (!afterMap.ContainsKey(id))
                    {
                        ids.Add(id);
                    }
                }
            }
            if (ids.Count == 0 && before != null)
            {
                for (int i = 0; i < before.Count; i++)
                {
                    ids.Add(before[i].Id ?? ("_idx_" + i.ToString(CultureInfo.InvariantCulture)));
                }
            }
            return ids;
        }

        private static bool TryParseHistoryStack(
            JsonValue stackVal,
            string stackName,
            EditionKind expectedEdition,
            int srcW,
            int srcH,
            List<List<AnnotationObject>> target,
            out string code,
            out string error)
        {
            if (stackVal == null || stackVal.Kind != JsonKind.Array)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Project manifest requires array '" + stackName + "'.";
                return false;
            }
            if (stackVal.ArrayValue.Count > ResourceBudgets.MaxUndoDepth)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Project '" + stackName + "' exceeds maximum depth " + ResourceBudgets.MaxUndoDepth.ToString(CultureInfo.InvariantCulture) + ".";
                return false;
            }

            for (int i = 0; i < stackVal.ArrayValue.Count; i++)
            {
                JsonValue entry = stackVal.ArrayValue[i];
                List<AnnotationObject> snapshot = new List<AnnotationObject>();
                JsonValue arrToParse = null;

                if (entry != null && entry.Kind == JsonKind.Array)
                {
                    arrToParse = entry;
                }
                else if (entry != null && entry.Kind == JsonKind.Object)
                {
                    JsonValue beforeVal = entry.Get("before");
                    if (beforeVal != null && beforeVal.Kind == JsonKind.Array)
                    {
                        arrToParse = beforeVal;
                    }
                }
                else
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Invalid entry in '" + stackName + "'.";
                    return false;
                }

                if (arrToParse != null)
                {
                    for (int j = 0; j < arrToParse.ArrayValue.Count; j++)
                    {
                        AnnotationObject obj;
                        if (!AnnotationObject.FromJson(arrToParse.ArrayValue[j], expectedEdition, srcW, srcH, true, out obj, out code, out error))
                        {
                            return false;
                        }
                        snapshot.Add(obj);
                    }
                }
                target.Add(snapshot);
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private static string GetIdempotencySidecarPath(string resolvedProjectPath)
        {
            return resolvedProjectPath + ".idempotency.json";
        }

        private static void LoadIdempotencySidecar(string resolvedProjectPath, ProjectManifest manifest)
        {
            string sidecar = GetIdempotencySidecarPath(resolvedProjectPath);
            if (!File.Exists(sidecar))
            {
                return;
            }
            try
            {
                string text = File.ReadAllText(sidecar, new UTF8Encoding(false));
                JsonValue root = StrictJson.Parse(text);
                if (root.Kind != JsonKind.Object)
                {
                    return;
                }
                for (int i = 0; i < root.Keys.Count; i++)
                {
                    string k = root.Keys[i];
                    JsonValue v = root.Get(k);
                    if (v != null && v.Kind == JsonKind.String)
                    {
                        RecordIdempotency(manifest, k, v.StringValue);
                    }
                }
            }
            catch (Exception)
            {
            }
        }

        private static bool SaveIdempotencySidecar(string resolvedProjectPath, ProjectManifest manifest, out string error)
        {
            string sidecar = GetIdempotencySidecarPath(resolvedProjectPath);
            if (manifest.IdempotencyLog == null || manifest.IdempotencyLog.Count == 0)
            {
                try
                {
                    if (File.Exists(sidecar))
                    {
                        File.Delete(sidecar);
                    }
                }
                catch (Exception)
                {
                }
                error = null;
                return true;
            }

            JsonValue obj = JsonValue.Object();
            for (int i = 0; i < manifest.IdempotencyOrder.Count; i++)
            {
                string reqId = manifest.IdempotencyOrder[i];
                string val;
                if (manifest.IdempotencyLog.TryGetValue(reqId, out val))
                {
                    obj.Set(reqId, JsonValue.FromString(val));
                }
            }
            return PathSafety.AtomicWriteText(sidecar, StrictJson.Serialize(obj, false), true, out error);
        }

        private static void RecordIdempotency(ProjectManifest manifest, string requestId, string value)
        {
            if (manifest.IdempotencyLog.ContainsKey(requestId))
            {
                manifest.IdempotencyLog[requestId] = value;
                return;
            }

            while (manifest.IdempotencyOrder.Count >= ProjectManifest.MaxIdempotencyEntries)
            {
                string oldest = manifest.IdempotencyOrder[0];
                manifest.IdempotencyOrder.RemoveAt(0);
                manifest.IdempotencyLog.Remove(oldest);
            }

            manifest.IdempotencyOrder.Add(requestId);
            manifest.IdempotencyLog[requestId] = value;
        }

        private static bool TryResolveSourceWithinWorkspace(
            string resolvedWorkspace,
            string resolvedProjectPath,
            string sourcePath,
            out string resolvedSourcePath,
            out string error)
        {
            if (!PathSafety.TryValidateWithinRoot(resolvedWorkspace, sourcePath, out resolvedSourcePath, out error))
            {
                return false;
            }

            if (File.Exists(resolvedSourcePath))
            {
                return true;
            }

            // If relative path was stored relative to project directory, check that too while still enforcing workspaceRoot containment
            if (!Path.IsPathRooted(sourcePath))
            {
                string projectDir = Path.GetDirectoryName(resolvedProjectPath);
                if (!string.IsNullOrEmpty(projectDir))
                {
                    string altCandidate = Path.Combine(projectDir, sourcePath);
                    string altResolved;
                    string altErr;
                    if (PathSafety.TryValidateWithinRoot(resolvedWorkspace, altCandidate, out altResolved, out altErr) && File.Exists(altResolved))
                    {
                        resolvedSourcePath = altResolved;
                        error = null;
                        return true;
                    }
                }
            }

            return true;
        }

        private static string ComputeRelativePath(string rootDir, string targetPath)
        {
            string normRoot = rootDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            StringComparison cmp = CooperativeCaptureLease.IsWindowsPlatform()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            if (targetPath.StartsWith(normRoot, cmp))
            {
                return targetPath.Substring(normRoot.Length);
            }
            return targetPath;
        }

        private static List<AnnotationObject> CloneObjectList(List<AnnotationObject> src)
        {
            List<AnnotationObject> copy = new List<AnnotationObject>(src != null ? src.Count : 0);
            if (src != null)
            {
                for (int i = 0; i < src.Count; i++)
                {
                    if (src[i] != null)
                    {
                        copy.Add(src[i].Clone());
                    }
                }
            }
            return copy;
        }

        private static int FindObjectIndexById(List<AnnotationObject> list, string id)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Id, id, StringComparison.Ordinal))
                {
                    return i;
                }
            }
            return -1;
        }

        private static void OffsetAnnotationObject(AnnotationObject obj, int dx, int dy)
        {
            obj.X += dx;
            obj.Y += dy;
            obj.X1 += dx;
            obj.Y1 += dy;
            obj.X2 += dx;
            obj.Y2 += dy;
            if (obj.HasPointer)
            {
                obj.PointerX += dx;
                obj.PointerY += dy;
            }
            if (obj.Points != null)
            {
                for (int i = 0; i < obj.Points.Count; i++)
                {
                    Point p = obj.Points[i];
                    obj.Points[i] = new Point(p.X + dx, p.Y + dy);
                }
            }
            if (obj.Segments != null)
            {
                for (int s = 0; s < obj.Segments.Count; s++)
                {
                    List<Point> seg = obj.Segments[s];
                    for (int i = 0; i < seg.Count; i++)
                    {
                        Point p = seg[i];
                        seg[i] = new Point(p.X + dx, p.Y + dy);
                    }
                }
            }
        }
    }
}
