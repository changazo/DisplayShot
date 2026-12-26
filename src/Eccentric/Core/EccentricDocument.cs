using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public sealed class EccentricDocument : IDisposable
    {
        public const int MaxIdempotencyEntries = 64;

        private readonly object _syncRoot;
        private readonly Bitmap _sourceBitmap;
        private readonly string _documentId;
        private readonly string _sourceSha256;
        private readonly int _widthPx;
        private readonly int _heightPx;

        private bool _sourceSensitive;
        private string _sessionId;
        private bool _containsRedactedExport;
        private int _revision;
        private List<AnnotationObject> _objects;
        private readonly List<List<AnnotationObject>> _undoStack;
        private readonly List<List<AnnotationObject>> _redoStack;
        private readonly Dictionary<string, string> _idempotencyLog;
        private readonly List<string> _idempotencyOrder;
        private int _nextAnnotationSeq;
        private bool _disposed;

        public EccentricDocument(
            Bitmap source,
            string documentId = null,
            string sourceSha256 = null,
            bool sourceSensitive = false,
            string sessionId = null)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            if (source.Width <= 0 || source.Height <= 0)
            {
                throw new ArgumentException("Source bitmap dimensions must be positive.", "source");
            }

            _syncRoot = new object();
            _sourceBitmap = ImageFileCodec.CloneClean32bppArgb(source);
            _widthPx = _sourceBitmap.Width;
            _heightPx = _sourceBitmap.Height;
            _documentId = !string.IsNullOrEmpty(documentId)
                ? documentId
                : "doc_" + Guid.NewGuid().ToString("N").Substring(0, 16);
            _sourceSha256 = !string.IsNullOrEmpty(sourceSha256)
                ? sourceSha256
                : ComputeBitmapSha256(_sourceBitmap);
            _sourceSensitive = sourceSensitive;
            _sessionId = sessionId;
            _containsRedactedExport = false;
            _revision = 0;
            _objects = new List<AnnotationObject>();
            _undoStack = new List<List<AnnotationObject>>();
            _redoStack = new List<List<AnnotationObject>>();
            _idempotencyLog = new Dictionary<string, string>(StringComparer.Ordinal);
            _idempotencyOrder = new List<string>();
            _nextAnnotationSeq = 1;
        }

        public static EccentricDocument FromProjectManifest(Bitmap source, ProjectManifest manifest, string sessionId = null)
        {
            if (manifest == null)
            {
                throw new ArgumentNullException("manifest");
            }

            EccentricDocument doc = new EccentricDocument(
                source,
                manifest.ProjectId,
                manifest.SourceSha256,
                manifest.SourceSensitive,
                sessionId);

            lock (doc._syncRoot)
            {
                doc._revision = manifest.Revision;
                doc._objects = CloneObjectList(manifest.Objects);
                RenumberStepsLocked(doc._objects);
                doc.AdvanceSequencePastExistingLocked(doc._objects);

                if (manifest.UndoStack != null)
                {
                    int start = Math.Max(0, manifest.UndoStack.Count - ResourceBudgets.MaxUndoDepth);
                    for (int i = start; i < manifest.UndoStack.Count; i++)
                    {
                        List<AnnotationObject> snap = CloneObjectList(manifest.UndoStack[i]);
                        doc.AdvanceSequencePastExistingLocked(snap);
                        doc._undoStack.Add(snap);
                    }
                }

                if (manifest.RedoStack != null)
                {
                    int start = Math.Max(0, manifest.RedoStack.Count - ResourceBudgets.MaxUndoDepth);
                    for (int i = start; i < manifest.RedoStack.Count; i++)
                    {
                        List<AnnotationObject> snap = CloneObjectList(manifest.RedoStack[i]);
                        doc.AdvanceSequencePastExistingLocked(snap);
                        doc._redoStack.Add(snap);
                    }
                }

                if (manifest.IdempotencyLog != null)
                {
                    foreach (KeyValuePair<string, string> kvp in manifest.IdempotencyLog)
                    {
                        doc.RecordIdempotencyLocked(kvp.Key, kvp.Value);
                    }
                }
            }

            return doc;
        }

        public object SyncRoot { get { return _syncRoot; } }
        public Bitmap SourceBitmap { get { return _sourceBitmap; } }
        public string DocumentId { get { return _documentId; } }
        public string SourceSha256 { get { return _sourceSha256; } }
        public int WidthPx { get { return _widthPx; } }
        public int HeightPx { get { return _heightPx; } }

        public bool SourceSensitive
        {
            get { lock (_syncRoot) { return _sourceSensitive; } }
            set { lock (_syncRoot) { _sourceSensitive = value; } }
        }

        public string SessionId
        {
            get { lock (_syncRoot) { return _sessionId; } }
            set { lock (_syncRoot) { _sessionId = value; } }
        }

        public bool ContainsRedactedExport
        {
            get { lock (_syncRoot) { return _containsRedactedExport; } }
        }

        public int Revision
        {
            get { lock (_syncRoot) { return _revision; } }
        }

        public List<AnnotationObject> Objects
        {
            get { lock (_syncRoot) { return CloneObjectList(_objects); } }
        }

        public int UndoDepth
        {
            get { lock (_syncRoot) { return _undoStack.Count; } }
        }

        public int RedoDepth
        {
            get { lock (_syncRoot) { return _redoStack.Count; } }
        }

        public Bitmap CloneSourceBitmap()
        {
            lock (_syncRoot)
            {
                EnsureNotDisposed();
                return ImageFileCodec.CloneClean32bppArgb(_sourceBitmap);
            }
        }

        public void RenumberSteps()
        {
            lock (_syncRoot)
            {
                EnsureNotDisposed();
                RenumberStepsLocked(_objects);
            }
        }

        public string HitTest(int x, int y)
        {
            lock (_syncRoot)
            {
                EnsureNotDisposed();
                if (_objects.Count == 0)
                {
                    return null;
                }

                List<AnnotationObject> ordered = EccentricRenderer.OrderObjectsStable(_objects);
                for (int i = ordered.Count - 1; i >= 0; i--)
                {
                    AnnotationObject obj = ordered[i];
                    if (obj != null && IsPointInAnnotation(obj, x, y))
                    {
                        return obj.Id;
                    }
                }
                return null;
            }
        }

        public bool ApplyUserBatch(
            JsonValue operations,
            out List<string> affectedIds,
            out string code,
            out string error)
        {
            affectedIds = new List<string>();

            lock (_syncRoot)
            {
                EnsureNotDisposed();

                if (!ValidateOperationsContainer(operations, out code, out error))
                {
                    return false;
                }

                List<AnnotationObject> preSnapshot = CloneObjectList(_objects);
                List<AnnotationObject> working = CloneObjectList(_objects);
                int stagedSeq = _nextAnnotationSeq;
                List<string> stagedAffected;

                if (!StageOperationsLocked(working, operations, ref stagedSeq, out stagedAffected, out code, out error))
                {
                    return false;
                }

                CommitMutationLocked(preSnapshot, working, stagedSeq);
                affectedIds = stagedAffected;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool ApplyAgentBatch(
            int expectedRevision,
            string requestId,
            JsonValue operations,
            out List<string> affectedIds,
            out bool replayedIdempotent,
            out string code,
            out string error)
        {
            affectedIds = new List<string>();
            replayedIdempotent = false;

            lock (_syncRoot)
            {
                EnsureNotDisposed();

                if (!ValidateOperationsContainer(operations, out code, out error))
                {
                    return false;
                }

                string payloadCanon = expectedRevision.ToString(CultureInfo.InvariantCulture)
                    + ":" + StrictJson.Serialize(operations, false);
                string payloadHash = CryptoHash.Sha256Hex(Encoding.UTF8.GetBytes(payloadCanon));

                if (!string.IsNullOrEmpty(requestId))
                {
                    string existingEntry;
                    if (_idempotencyLog.TryGetValue(requestId, out existingEntry))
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
                        code = ErrorCodes.OK;
                        error = null;
                        return true;
                    }
                }

                if (_revision != expectedRevision)
                {
                    code = ErrorCodes.REVISION_CONFLICT;
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "Expected document revision {0}, but current revision is {1}.",
                        expectedRevision,
                        _revision);
                    return false;
                }

                List<AnnotationObject> preSnapshot = CloneObjectList(_objects);
                List<AnnotationObject> working = CloneObjectList(_objects);
                int stagedSeq = _nextAnnotationSeq;
                List<string> stagedAffected;

                if (!StageOperationsLocked(working, operations, ref stagedSeq, out stagedAffected, out code, out error))
                {
                    return false;
                }

                CommitMutationLocked(preSnapshot, working, stagedSeq);

                if (!string.IsNullOrEmpty(requestId))
                {
                    string logVal = payloadHash
                        + "|" + _revision.ToString(CultureInfo.InvariantCulture)
                        + "|" + string.Join(",", stagedAffected.ToArray());
                    RecordIdempotencyLocked(requestId, logVal);
                }

                affectedIds = stagedAffected;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool Undo(int? expectedRevision, out string code, out string error)
        {
            lock (_syncRoot)
            {
                EnsureNotDisposed();

                if (expectedRevision.HasValue && _revision != expectedRevision.Value)
                {
                    code = ErrorCodes.REVISION_CONFLICT;
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "Expected document revision {0}, but current revision is {1}.",
                        expectedRevision.Value,
                        _revision);
                    return false;
                }

                if (_undoStack.Count == 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Nothing to undo in document history.";
                    return false;
                }

                List<AnnotationObject> prevSnapshot = _undoStack[_undoStack.Count - 1];
                _undoStack.RemoveAt(_undoStack.Count - 1);

                PushBounded(_redoStack, CloneObjectList(_objects));
                _objects = CloneObjectList(prevSnapshot);
                RenumberStepsLocked(_objects);
                _revision++;

                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool Redo(int? expectedRevision, out string code, out string error)
        {
            lock (_syncRoot)
            {
                EnsureNotDisposed();

                if (expectedRevision.HasValue && _revision != expectedRevision.Value)
                {
                    code = ErrorCodes.REVISION_CONFLICT;
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "Expected document revision {0}, but current revision is {1}.",
                        expectedRevision.Value,
                        _revision);
                    return false;
                }

                if (_redoStack.Count == 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Nothing to redo in document history.";
                    return false;
                }

                List<AnnotationObject> nextSnapshot = _redoStack[_redoStack.Count - 1];
                _redoStack.RemoveAt(_redoStack.Count - 1);

                PushBounded(_undoStack, CloneObjectList(_objects));
                _objects = CloneObjectList(nextSnapshot);
                RenumberStepsLocked(_objects);
                _revision++;

                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public void RenderPreview(
            int maxSide,
            out Bitmap preview,
            out SourceToOutputTransform transform,
            out List<string> warnings)
        {
            int effectiveMaxSide = maxSide > 0 ? maxSide : ResourceBudgets.DefaultPreviewMaxSide;

            List<AnnotationObject> snapshot;
            lock (_syncRoot)
            {
                EnsureNotDisposed();
                snapshot = CloneObjectList(_objects);
            }

            using (EccentricRenderResult fullRes = EccentricRenderer.Render(_sourceBitmap, snapshot))
            {
                warnings = new List<string>(fullRes.Warnings);

                if (_widthPx <= effectiveMaxSide && _heightPx <= effectiveMaxSide)
                {
                    preview = fullRes.Image;
                    fullRes.Image = null;
                    transform = SourceToOutputTransform.Identity(_widthPx, _heightPx);
                    return;
                }

                double scale = Math.Min((double)effectiveMaxSide / _widthPx, (double)effectiveMaxSide / _heightPx);
                int outW = Math.Max(1, (int)Math.Round(_widthPx * scale));
                int outH = Math.Max(1, (int)Math.Round(_heightPx * scale));
                double sx = (double)outW / _widthPx;
                double sy = (double)outH / _heightPx;

                Bitmap scaled = new Bitmap(outW, outH, PixelFormat.Format32bppArgb);
                try
                {
                    using (Graphics g = Graphics.FromImage(scaled))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.CompositingQuality = CompositingQuality.HighQuality;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.DrawImage(
                            fullRes.Image,
                            new Rectangle(0, 0, outW, outH),
                            0,
                            0,
                            fullRes.Image.Width,
                            fullRes.Image.Height,
                            GraphicsUnit.Pixel);
                    }

                    // Re-enforce opaque redactions after resampling so bicubic interpolation can never leak boundary pixels
                    List<AnnotationObject> scaledRedacts = BuildScaledRedactions(snapshot, sx, sy, outW, outH);
                    if (scaledRedacts.Count > 0)
                    {
                        bool verified;
                        EccentricRenderer.ApplyAndVerifyFinalRedactions(scaled, scaledRedacts, out verified);
                    }

                    preview = scaled;
                    scaled = null;
                    transform = new SourceToOutputTransform(0.0, 0.0, sx, sy, _widthPx, _heightPx, outW, outH);
                }
                finally
                {
                    if (scaled != null)
                    {
                        scaled.Dispose();
                    }
                }
            }
        }

        public EccentricRenderResult RenderFinal()
        {
            List<AnnotationObject> snapshot;
            lock (_syncRoot)
            {
                EnsureNotDisposed();
                snapshot = CloneObjectList(_objects);
            }
            return EccentricRenderer.Render(_sourceBitmap, snapshot);
        }

        public bool ExportFlattened(
            string targetPath,
            string format,
            int jpegQuality,
            bool allowOverwrite,
            bool stripMetadata,
            bool isRedactedDerivative,
            out ArtifactReceipt receipt,
            out List<string> warnings,
            out string code,
            out string error)
        {
            receipt = null;
            warnings = new List<string>();

            List<AnnotationObject> snapshot;
            int rev;
            lock (_syncRoot)
            {
                EnsureNotDisposed();
                snapshot = CloneObjectList(_objects);
                rev = _revision;
            }

            using (EccentricRenderResult rendered = EccentricRenderer.Render(_sourceBitmap, snapshot))
            {
                warnings = new List<string>(rendered.Warnings);

                if (isRedactedDerivative && rendered.ContainsRedactions && !rendered.RedactionVerified)
                {
                    code = ErrorCodes.INTERNAL_ERROR;
                    error = "Opaque redaction verification failed prior to export.";
                    return false;
                }

                bool effectiveStripMetadata = stripMetadata || isRedactedDerivative;
                string ownership = isRedactedDerivative ? "redacted_export" : "user_export";

                if (!ImageFileCodec.TrySaveBitmapAtomic(
                    rendered.Image,
                    targetPath,
                    format,
                    jpegQuality,
                    allowOverwrite,
                    effectiveStripMetadata,
                    ownership,
                    null,
                    isRedactedDerivative,
                    rev,
                    rendered.Transform,
                    out receipt,
                    out code,
                    out error))
                {
                    return false;
                }

                if (isRedactedDerivative)
                {
                    receipt.Redacted = true;
                    receipt.DisclosureMode = "redacted_derivative";
                    lock (_syncRoot)
                    {
                        _containsRedactedExport = true;
                    }
                }

                return true;
            }
        }

        public bool SamplePixel(
            int x,
            int y,
            bool useComposite,
            out Color color,
            out string hex,
            out string rgb,
            out string error)
        {
            if (!useComposite)
            {
                lock (_syncRoot)
                {
                    EnsureNotDisposed();
                    color = EccentricRenderer.SamplePixel(_sourceBitmap, null, x, y, false, out hex, out rgb, out error);
                    return error == null;
                }
            }

            using (EccentricRenderResult composite = RenderFinal())
            {
                color = EccentricRenderer.SamplePixel(_sourceBitmap, composite.Image, x, y, true, out hex, out rgb, out error);
                return error == null;
            }
        }

        public JsonValue ToInfoJson()
        {
            lock (_syncRoot)
            {
                EnsureNotDisposed();

                bool containsRedactions = false;
                for (int i = 0; i < _objects.Count; i++)
                {
                    if (_objects[i] != null && _objects[i].Kind == AnnotationKind.Redact)
                    {
                        containsRedactions = true;
                        break;
                    }
                }

                JsonValue obj = JsonValue.Object();
                obj.Set("documentId", JsonValue.FromString(_documentId));
                obj.Set("revision", JsonValue.FromInt(_revision));
                obj.Set("widthPx", JsonValue.FromInt(_widthPx));
                obj.Set("heightPx", JsonValue.FromInt(_heightPx));
                obj.Set("sourceSha256", JsonValue.FromString(_sourceSha256));
                obj.Set("objectCount", JsonValue.FromInt(_objects.Count));
                obj.Set("undoDepth", JsonValue.FromInt(_undoStack.Count));
                obj.Set("redoDepth", JsonValue.FromInt(_redoStack.Count));
                obj.Set("containsRedactions", JsonValue.FromBool(containsRedactions));
                obj.Set("coordinateSpace", JsonValue.FromString(AnnotationPlanParser.ExpectedCoordinateSpace));
                return obj;
            }
        }

        public void Dispose()
        {
            lock (_syncRoot)
            {
                if (_disposed)
                {
                    return;
                }
                _disposed = true;
                if (_sourceBitmap != null)
                {
                    _sourceBitmap.Dispose();
                }
            }
        }

        private void EnsureNotDisposed()
        {
            if (_disposed)
            {
                throw new ObjectDisposedException("EccentricDocument");
            }
        }

        private static bool ValidateOperationsContainer(JsonValue operations, out string code, out string error)
        {
            if (operations == null || operations.Kind != JsonKind.Array)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Operations payload must be a JSON array.";
                return false;
            }
            if (operations.ArrayValue.Count == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Operations array cannot be empty.";
                return false;
            }
            if (operations.ArrayValue.Count > ResourceBudgets.MaxBatchOperations)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Batch operations count exceeds maximum allowed "
                    + ResourceBudgets.MaxBatchOperations.ToString(CultureInfo.InvariantCulture) + ".";
                return false;
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private bool StageOperationsLocked(
            List<AnnotationObject> working,
            JsonValue operations,
            ref int nextSeq,
            out List<string> stagedAffected,
            out string code,
            out string error)
        {
            stagedAffected = new List<string>();

            for (int i = 0; i < operations.ArrayValue.Count; i++)
            {
                JsonValue opItem = operations.ArrayValue[i];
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
                    if (!StageAddOp(working, opItem, i, ref nextSeq, stagedAffected, out code, out error))
                    {
                        return false;
                    }
                }
                else if (opName == "move")
                {
                    if (!StageMoveOp(working, opItem, i, stagedAffected, out code, out error))
                    {
                        return false;
                    }
                }
                else if (opName == "resize")
                {
                    if (!StageResizeOp(working, opItem, i, stagedAffected, out code, out error))
                    {
                        return false;
                    }
                }
                else if (opName == "restyle" || opName == "update")
                {
                    if (!StageRestyleOrUpdateOp(working, opItem, i, opName, stagedAffected, out code, out error))
                    {
                        return false;
                    }
                }
                else if (opName == "delete")
                {
                    if (!StageDeleteOp(working, opItem, i, stagedAffected, out code, out error))
                    {
                        return false;
                    }
                }
                else if (opName == "duplicate")
                {
                    if (!StageDuplicateOp(working, opItem, i, ref nextSeq, stagedAffected, out code, out error))
                    {
                        return false;
                    }
                }
                else if (opName == "reorder")
                {
                    if (!StageReorderOp(working, opItem, i, stagedAffected, out code, out error))
                    {
                        return false;
                    }
                }
                else if (opName == "clear")
                {
                    if (!EnsureAllowedOpKeys(opItem, new string[] { "op" }, "op[" + i.ToString(CultureInfo.InvariantCulture) + "] clear", out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    for (int k = 0; k < working.Count; k++)
                    {
                        stagedAffected.Add(working[k].Id);
                    }
                    working.Clear();
                }
                else
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Unknown operation '" + opName + "'. Supported: add, move, resize, restyle, update, delete, duplicate, reorder, clear.";
                    return false;
                }
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private bool StageAddOp(
            List<AnnotationObject> working,
            JsonValue opItem,
            int opIndex,
            ref int nextSeq,
            List<string> stagedAffected,
            out string code,
            out string error)
        {
            if (!EnsureAllowedOpKeys(opItem, new string[] { "op", "object" }, "op[" + opIndex.ToString(CultureInfo.InvariantCulture) + "] add", out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            if (working.Count >= ResourceBudgets.MaxBatchOperations)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Document object count limit reached (" + ResourceBudgets.MaxBatchOperations.ToString(CultureInfo.InvariantCulture) + ").";
                return false;
            }

            JsonValue objJson = opItem.Get("object");
            if (objJson != null && objJson.Kind == JsonKind.Object)
            {
                JsonValue kindVal = objJson.Get("kind");
                if (kindVal != null && kindVal.Kind == JsonKind.String
                    && string.Equals(kindVal.StringValue, "step", StringComparison.Ordinal)
                    && objJson.Get("stepNumber") == null)
                {
                    objJson = CloneJsonObject(objJson);
                    objJson.Set("stepNumber", JsonValue.FromInt(1));
                }
            }

            AnnotationObject parsedObj;
            if (!AnnotationObject.FromJson(objJson, EditionKind.Eccentric, _widthPx, _heightPx, false, out parsedObj, out code, out error))
            {
                error = "op[" + opIndex.ToString(CultureInfo.InvariantCulture) + "] add: " + error;
                return false;
            }

            if (string.IsNullOrEmpty(parsedObj.Id))
            {
                parsedObj.Id = GenerateNextId(working, ref nextSeq);
            }
            else
            {
                if (FindObjectIndexById(working, parsedObj.Id) >= 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "op[" + opIndex.ToString(CultureInfo.InvariantCulture) + "] add: Object id '" + parsedObj.Id + "' already exists.";
                    return false;
                }
                AdvanceSequenceIfMatches(parsedObj.Id, ref nextSeq);
            }

            working.Add(parsedObj);
            stagedAffected.Add(parsedObj.Id);
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private bool StageMoveOp(
            List<AnnotationObject> working,
            JsonValue opItem,
            int opIndex,
            List<string> stagedAffected,
            out string code,
            out string error)
        {
            string ctx = "op[" + opIndex.ToString(CultureInfo.InvariantCulture) + "] move";
            if (!EnsureAllowedOpKeys(opItem, new string[] { "op", "id", "dx", "dy" }, ctx, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            string targetId;
            int idx;
            if (!TryResolveTargetObject(working, opItem, ctx, out targetId, out idx, out code, out error))
            {
                return false;
            }

            int dx, dy;
            if (!TryGetRequiredInt(opItem, "dx", -_widthPx, _widthPx, out dx, out error)
                || !TryGetRequiredInt(opItem, "dy", -_heightPx, _heightPx, out dy, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = ctx + ": " + error;
                return false;
            }

            AnnotationObject moved = working[idx].Clone();
            OffsetAnnotationObject(moved, dx, dy);

            AnnotationObject validated;
            if (!AnnotationObject.FromJson(moved.ToJson(), EditionKind.Eccentric, _widthPx, _heightPx, true, out validated, out code, out error))
            {
                error = ctx + " out of bounds: " + error;
                return false;
            }

            working[idx] = validated;
            stagedAffected.Add(targetId);
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private bool StageResizeOp(
            List<AnnotationObject> working,
            JsonValue opItem,
            int opIndex,
            List<string> stagedAffected,
            out string code,
            out string error)
        {
            string ctx = "op[" + opIndex.ToString(CultureInfo.InvariantCulture) + "] resize";
            if (!EnsureAllowedOpKeys(opItem, new string[] { "op", "id", "geometry", "preserveAspect" }, ctx, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            string targetId;
            int idx;
            if (!TryResolveTargetObject(working, opItem, ctx, out targetId, out idx, out code, out error))
            {
                return false;
            }

            JsonValue newGeom = opItem.Get("geometry");
            if (newGeom == null || newGeom.Kind != JsonKind.Object)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = ctx + ": Requires object 'geometry'.";
                return false;
            }

            bool preserveAspect = false;
            JsonValue paVal = opItem.Get("preserveAspect");
            if (paVal != null && paVal.Kind != JsonKind.Null)
            {
                if (paVal.Kind != JsonKind.Bool)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + ": 'preserveAspect' must be a boolean.";
                    return false;
                }
                preserveAspect = paVal.BoolValue;
            }

            AnnotationObject current = working[idx];
            JsonValue currentJson = current.ToJson();
            JsonValue mergedGeom = MergeJsonObjects(currentJson.Get("geometry"), newGeom, true);

            if (preserveAspect && IsBoxSizedKind(current.Kind) && current.Width > 0 && current.Height > 0)
            {
                JsonValue wVal = newGeom.Get("width");
                JsonValue hVal = newGeom.Get("height");
                if (wVal != null || hVal != null)
                {
                    int newW = current.Width;
                    int newH = current.Height;
                    if (wVal != null && !TryGetRequiredInt(newGeom, "width", 1, _widthPx, out newW, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = ctx + ": " + error;
                        return false;
                    }
                    if (hVal != null && !TryGetRequiredInt(newGeom, "height", 1, _heightPx, out newH, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = ctx + ": " + error;
                        return false;
                    }

                    if (wVal != null && hVal == null)
                    {
                        newH = Math.Max(1, (int)Math.Round((double)newW * current.Height / current.Width));
                    }
                    else if (hVal != null && wVal == null)
                    {
                        newW = Math.Max(1, (int)Math.Round((double)newH * current.Width / current.Height));
                    }
                    else
                    {
                        int fitH = Math.Max(1, (int)Math.Round((double)newW * current.Height / current.Width));
                        if (fitH <= newH)
                        {
                            newH = fitH;
                        }
                        else
                        {
                            newW = Math.Max(1, (int)Math.Round((double)newH * current.Width / current.Height));
                        }
                    }

                    mergedGeom.Set("width", JsonValue.FromInt(newW));
                    mergedGeom.Set("height", JsonValue.FromInt(newH));
                }
            }

            currentJson.Set("geometry", mergedGeom);

            AnnotationObject validated;
            if (!AnnotationObject.FromJson(currentJson, EditionKind.Eccentric, _widthPx, _heightPx, true, out validated, out code, out error))
            {
                error = ctx + ": " + error;
                return false;
            }

            working[idx] = validated;
            stagedAffected.Add(targetId);
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private bool StageRestyleOrUpdateOp(
            List<AnnotationObject> working,
            JsonValue opItem,
            int opIndex,
            string opName,
            List<string> stagedAffected,
            out string code,
            out string error)
        {
            string ctx = "op[" + opIndex.ToString(CultureInfo.InvariantCulture) + "] " + opName;
            string targetId;
            int idx;
            if (!TryResolveTargetObject(working, opItem, ctx, out targetId, out idx, out code, out error))
            {
                return false;
            }

            JsonValue fullObjVal = opItem.Get("object");
            if (fullObjVal != null)
            {
                if (!EnsureAllowedOpKeys(opItem, new string[] { "op", "id", "object" }, ctx, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }

                AnnotationObject parsedObj;
                if (!AnnotationObject.FromJson(fullObjVal, EditionKind.Eccentric, _widthPx, _heightPx, false, out parsedObj, out code, out error))
                {
                    error = ctx + ": " + error;
                    return false;
                }
                if (!string.IsNullOrEmpty(parsedObj.Id) && !string.Equals(parsedObj.Id, targetId, StringComparison.Ordinal))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + ": object.id does not match target 'id'.";
                    return false;
                }
                parsedObj.Id = targetId;
                working[idx] = parsedObj;
                stagedAffected.Add(targetId);
                code = ErrorCodes.OK;
                error = null;
                return true;
            }

            if (!EnsureAllowedOpKeys(opItem, new string[] { "op", "id", "style", "text", "geometry", "zIndex", "stepNumber" }, ctx, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            JsonValue styleVal = opItem.Get("style");
            JsonValue textVal = opItem.Get("text");
            JsonValue geomVal = opItem.Get("geometry");
            JsonValue zVal = opItem.Get("zIndex");
            JsonValue stepVal = opItem.Get("stepNumber");

            if (styleVal == null && textVal == null && geomVal == null && zVal == null && stepVal == null)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = ctx + ": Requires 'object' or at least one of 'style', 'text', 'geometry', 'zIndex'.";
                return false;
            }

            JsonValue currentJson = working[idx].ToJson();

            if (styleVal != null)
            {
                if (styleVal.Kind != JsonKind.Object)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + ": 'style' must be a JSON object.";
                    return false;
                }
                currentJson.Set("style", MergeJsonObjects(currentJson.Get("style"), styleVal, true));
            }

            if (geomVal != null)
            {
                if (geomVal.Kind != JsonKind.Object)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + ": 'geometry' must be a JSON object.";
                    return false;
                }
                currentJson.Set("geometry", MergeJsonObjects(currentJson.Get("geometry"), geomVal, true));
            }

            if (textVal != null)
            {
                currentJson.Set("text", textVal);
            }

            if (zVal != null)
            {
                if (zVal.Kind == JsonKind.Null)
                {
                    currentJson = RemoveJsonKey(currentJson, "zIndex");
                }
                else
                {
                    currentJson.Set("zIndex", zVal);
                }
            }

            if (stepVal != null)
            {
                currentJson.Set("stepNumber", stepVal);
            }

            AnnotationObject validated;
            if (!AnnotationObject.FromJson(currentJson, EditionKind.Eccentric, _widthPx, _heightPx, true, out validated, out code, out error))
            {
                error = ctx + ": " + error;
                return false;
            }

            working[idx] = validated;
            stagedAffected.Add(targetId);
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private bool StageDeleteOp(
            List<AnnotationObject> working,
            JsonValue opItem,
            int opIndex,
            List<string> stagedAffected,
            out string code,
            out string error)
        {
            string ctx = "op[" + opIndex.ToString(CultureInfo.InvariantCulture) + "] delete";
            if (!EnsureAllowedOpKeys(opItem, new string[] { "op", "id" }, ctx, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            string targetId;
            int idx;
            if (!TryResolveTargetObject(working, opItem, ctx, out targetId, out idx, out code, out error))
            {
                return false;
            }

            working.RemoveAt(idx);
            stagedAffected.Add(targetId);
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private bool StageDuplicateOp(
            List<AnnotationObject> working,
            JsonValue opItem,
            int opIndex,
            ref int nextSeq,
            List<string> stagedAffected,
            out string code,
            out string error)
        {
            string ctx = "op[" + opIndex.ToString(CultureInfo.InvariantCulture) + "] duplicate";
            if (!EnsureAllowedOpKeys(opItem, new string[] { "op", "id", "offsetX", "offsetY", "newId" }, ctx, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            if (working.Count >= ResourceBudgets.MaxBatchOperations)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = "Document object count limit reached (" + ResourceBudgets.MaxBatchOperations.ToString(CultureInfo.InvariantCulture) + ").";
                return false;
            }

            string targetId;
            int idx;
            if (!TryResolveTargetObject(working, opItem, ctx, out targetId, out idx, out code, out error))
            {
                return false;
            }

            int offsetX = 16;
            int offsetY = 16;
            JsonValue oxVal = opItem.Get("offsetX");
            if (oxVal != null)
            {
                if (!TryGetBoundedIntValue(oxVal, "offsetX", -_widthPx, _widthPx, out offsetX, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + ": " + error;
                    return false;
                }
            }
            JsonValue oyVal = opItem.Get("offsetY");
            if (oyVal != null)
            {
                if (!TryGetBoundedIntValue(oyVal, "offsetY", -_heightPx, _heightPx, out offsetY, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + ": " + error;
                    return false;
                }
            }

            string newId;
            JsonValue newIdVal = opItem.Get("newId");
            if (newIdVal != null && newIdVal.Kind != JsonKind.Null)
            {
                if (newIdVal.Kind != JsonKind.String || newIdVal.StringValue.Length < 1 || newIdVal.StringValue.Length > 128)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + ": 'newId' must be a string between 1 and 128 characters.";
                    return false;
                }
                newId = newIdVal.StringValue;
                if (FindObjectIndexById(working, newId) >= 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = ctx + ": Target id '" + newId + "' already exists.";
                    return false;
                }
                AdvanceSequenceIfMatches(newId, ref nextSeq);
            }
            else
            {
                newId = GenerateNextId(working, ref nextSeq);
            }

            AnnotationObject dup = working[idx].Clone();
            dup.Id = newId;
            OffsetAnnotationObject(dup, offsetX, offsetY);

            AnnotationObject validatedDup;
            if (!AnnotationObject.FromJson(dup.ToJson(), EditionKind.Eccentric, _widthPx, _heightPx, true, out validatedDup, out code, out error))
            {
                error = ctx + " out of bounds: " + error;
                return false;
            }

            working.Add(validatedDup);
            stagedAffected.Add(validatedDup.Id);
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private bool StageReorderOp(
            List<AnnotationObject> working,
            JsonValue opItem,
            int opIndex,
            List<string> stagedAffected,
            out string code,
            out string error)
        {
            string ctx = "op[" + opIndex.ToString(CultureInfo.InvariantCulture) + "] reorder";
            if (!EnsureAllowedOpKeys(opItem, new string[] { "op", "id", "action" }, ctx, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            string targetId;
            int idx;
            if (!TryResolveTargetObject(working, opItem, ctx, out targetId, out idx, out code, out error))
            {
                return false;
            }

            JsonValue actionVal = opItem.Get("action");
            if (actionVal == null || actionVal.Kind != JsonKind.String)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = ctx + ": Requires string 'action'.";
                return false;
            }

            string action = actionVal.StringValue;
            if (action != "bring_forward"
                && action != "send_backward"
                && action != "bring_to_front"
                && action != "send_to_back")
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = ctx + ": Unknown reorder action '" + action + "'. Expected bring_forward, send_backward, bring_to_front, or send_to_back.";
                return false;
            }

            // Normalize explicit ZIndex into list order so z-order operations remain unambiguous
            bool anyZ = false;
            for (int i = 0; i < working.Count; i++)
            {
                if (working[i].ZIndex.HasValue)
                {
                    anyZ = true;
                    break;
                }
            }
            if (anyZ)
            {
                List<AnnotationObject> sorted = EccentricRenderer.OrderObjectsStable(working);
                working.Clear();
                for (int i = 0; i < sorted.Count; i++)
                {
                    sorted[i].ZIndex = null;
                    working.Add(sorted[i]);
                }
                idx = FindObjectIndexById(working, targetId);
            }

            if (action == "bring_forward")
            {
                if (idx < working.Count - 1)
                {
                    AnnotationObject tmp = working[idx + 1];
                    working[idx + 1] = working[idx];
                    working[idx] = tmp;
                }
            }
            else if (action == "send_backward")
            {
                if (idx > 0)
                {
                    AnnotationObject tmp = working[idx - 1];
                    working[idx - 1] = working[idx];
                    working[idx] = tmp;
                }
            }
            else if (action == "bring_to_front")
            {
                if (idx < working.Count - 1)
                {
                    AnnotationObject item = working[idx];
                    working.RemoveAt(idx);
                    working.Add(item);
                }
            }
            else if (action == "send_to_back")
            {
                if (idx > 0)
                {
                    AnnotationObject item = working[idx];
                    working.RemoveAt(idx);
                    working.Insert(0, item);
                }
            }

            stagedAffected.Add(targetId);
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private void CommitMutationLocked(
            List<AnnotationObject> preSnapshot,
            List<AnnotationObject> working,
            int nextSeq)
        {
            PushBounded(_undoStack, preSnapshot);
            _redoStack.Clear();
            RenumberStepsLocked(working);
            _objects = working;
            _nextAnnotationSeq = nextSeq;
            _revision++;
        }

        private static void PushBounded(List<List<AnnotationObject>> stack, List<AnnotationObject> snapshot)
        {
            while (stack.Count >= ResourceBudgets.MaxUndoDepth)
            {
                stack.RemoveAt(0);
            }
            stack.Add(snapshot);
        }

        private void RecordIdempotencyLocked(string requestId, string value)
        {
            if (_idempotencyLog.ContainsKey(requestId))
            {
                _idempotencyLog[requestId] = value;
                return;
            }

            while (_idempotencyOrder.Count >= MaxIdempotencyEntries)
            {
                string oldest = _idempotencyOrder[0];
                _idempotencyOrder.RemoveAt(0);
                _idempotencyLog.Remove(oldest);
            }

            _idempotencyOrder.Add(requestId);
            _idempotencyLog[requestId] = value;
        }

        private static void RenumberStepsLocked(List<AnnotationObject> list)
        {
            if (list == null)
            {
                return;
            }

            int stepNumber = 1;
            for (int i = 0; i < list.Count; i++)
            {
                AnnotationObject obj = list[i];
                if (obj != null && obj.Kind == AnnotationKind.Step)
                {
                    obj.StepNumber = stepNumber;
                    stepNumber++;
                }
            }
        }

        private void AdvanceSequencePastExistingLocked(List<AnnotationObject> list)
        {
            if (list == null)
            {
                return;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && !string.IsNullOrEmpty(list[i].Id))
                {
                    AdvanceSequenceIfMatches(list[i].Id, ref _nextAnnotationSeq);
                }
            }
        }

        private static string GenerateNextId(List<AnnotationObject> existing, ref int nextSeq)
        {
            while (true)
            {
                string candidate = "ann_" + nextSeq.ToString(CultureInfo.InvariantCulture);
                nextSeq++;
                if (FindObjectIndexById(existing, candidate) < 0)
                {
                    return candidate;
                }
            }
        }

        private static void AdvanceSequenceIfMatches(string id, ref int nextSeq)
        {
            if (string.IsNullOrEmpty(id) || !id.StartsWith("ann_", StringComparison.Ordinal))
            {
                return;
            }
            int parsed;
            if (int.TryParse(id.Substring(4), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                if (parsed >= nextSeq)
                {
                    nextSeq = parsed + 1;
                }
            }
        }

        private static bool TryResolveTargetObject(
            List<AnnotationObject> working,
            JsonValue opItem,
            string context,
            out string id,
            out int index,
            out string code,
            out string error)
        {
            id = null;
            index = -1;
            JsonValue idVal = opItem.Get("id");
            if (idVal == null || idVal.Kind != JsonKind.String || idVal.StringValue.Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = context + ": Requires non-empty string 'id'.";
                return false;
            }

            id = idVal.StringValue;
            index = FindObjectIndexById(working, id);
            if (index < 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = context + ": Object id '" + id + "' not found.";
                return false;
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private static bool EnsureAllowedOpKeys(JsonValue obj, string[] allowedKeys, string context, out string error)
        {
            for (int i = 0; i < obj.Keys.Count; i++)
            {
                string k = obj.Keys[i];
                bool found = false;
                for (int j = 0; j < allowedKeys.Length; j++)
                {
                    if (string.Equals(k, allowedKeys[j], StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found)
                {
                    error = context + ": Unknown property '" + k + "'.";
                    return false;
                }
            }
            error = null;
            return true;
        }

        private static bool TryGetRequiredInt(JsonValue obj, string key, int min, int max, out int value, out string error)
        {
            value = 0;
            JsonValue val = obj.Get(key);
            if (val == null)
            {
                error = "Missing required integer property '" + key + "'.";
                return false;
            }
            return TryGetBoundedIntValue(val, key, min, max, out value, out error);
        }

        private static bool TryGetBoundedIntValue(JsonValue val, string name, int min, int max, out int value, out string error)
        {
            value = 0;
            long l;
            if (val == null || !val.AsInt(out l))
            {
                error = "Property '" + name + "' must be an integer.";
                return false;
            }
            if (l < min || l > max)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Property '{0}' value {1} is out of allowed range [{2}, {3}].",
                    name,
                    l,
                    min,
                    max);
                return false;
            }
            value = (int)l;
            error = null;
            return true;
        }

        private static bool IsBoxSizedKind(AnnotationKind kind)
        {
            return kind == AnnotationKind.Rectangle
                || kind == AnnotationKind.Oval
                || kind == AnnotationKind.Pixelate
                || kind == AnnotationKind.Spotlight
                || kind == AnnotationKind.Redact
                || kind == AnnotationKind.Blur
                || kind == AnnotationKind.Text;
        }

        private static JsonValue CloneJsonObject(JsonValue src)
        {
            JsonValue copy = JsonValue.Object();
            if (src != null && src.Kind == JsonKind.Object)
            {
                for (int i = 0; i < src.Keys.Count; i++)
                {
                    string k = src.Keys[i];
                    copy.Set(k, src.Get(k));
                }
            }
            return copy;
        }

        private static JsonValue MergeJsonObjects(JsonValue baseObj, JsonValue patchObj, bool omitNullPatchKeys)
        {
            JsonValue merged = CloneJsonObject(baseObj);
            if (patchObj == null || patchObj.Kind != JsonKind.Object)
            {
                return merged;
            }

            for (int i = 0; i < patchObj.Keys.Count; i++)
            {
                string k = patchObj.Keys[i];
                JsonValue v = patchObj.Get(k);
                if (omitNullPatchKeys && (v == null || v.Kind == JsonKind.Null))
                {
                    merged = RemoveJsonKey(merged, k);
                }
                else
                {
                    merged.Set(k, v);
                }
            }

            return merged;
        }

        private static JsonValue RemoveJsonKey(JsonValue obj, string keyToRemove)
        {
            JsonValue filtered = JsonValue.Object();
            if (obj != null && obj.Kind == JsonKind.Object)
            {
                for (int i = 0; i < obj.Keys.Count; i++)
                {
                    string k = obj.Keys[i];
                    if (!string.Equals(k, keyToRemove, StringComparison.Ordinal))
                    {
                        filtered.Set(k, obj.Get(k));
                    }
                }
            }
            return filtered;
        }

        private static List<AnnotationObject> CloneObjectList(IList<AnnotationObject> src)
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
                    if (seg != null)
                    {
                        for (int i = 0; i < seg.Count; i++)
                        {
                            Point p = seg[i];
                            seg[i] = new Point(p.X + dx, p.Y + dy);
                        }
                    }
                }
            }
        }

        private static bool IsPointInAnnotation(AnnotationObject obj, int x, int y)
        {
            switch (obj.Kind)
            {
                case AnnotationKind.Rectangle:
                case AnnotationKind.Oval:
                case AnnotationKind.Pixelate:
                case AnnotationKind.Spotlight:
                case AnnotationKind.Redact:
                case AnnotationKind.Blur:
                    return x >= obj.X && x <= obj.X + obj.Width
                        && y >= obj.Y && y <= obj.Y + obj.Height;

                case AnnotationKind.Text:
                {
                    SizeF bounds = MeasureTextBoundingSize(obj);
                    return x >= obj.X && x <= obj.X + bounds.Width
                        && y >= obj.Y && y <= obj.Y + bounds.Height;
                }

                case AnnotationKind.Line:
                case AnnotationKind.Arrow:
                {
                    double tol = Math.Max(6.0, obj.WidthPx * 0.5 + 4.0);
                    return DistancePointToSegment(x, y, obj.X1, obj.Y1, obj.X2, obj.Y2) <= tol;
                }

                case AnnotationKind.Brush:
                case AnnotationKind.Highlight:
                {
                    double tol = Math.Max(6.0, obj.WidthPx * 0.5 + 4.0);
                    if (IsPointNearPolyline(x, y, obj.Points, tol))
                    {
                        return true;
                    }
                    if (obj.Segments != null)
                    {
                        for (int i = 0; i < obj.Segments.Count; i++)
                        {
                            if (IsPointNearPolyline(x, y, obj.Segments[i], tol))
                            {
                                return true;
                            }
                        }
                    }
                    return false;
                }

                case AnnotationKind.Step:
                {
                    int fontSize = obj.FontSizePx > 0 ? obj.FontSizePx : 14;
                    int diameter = obj.WidthPx >= 12 ? obj.WidthPx : Math.Max(24, fontSize + 10);
                    double radius = diameter * 0.5;
                    if (DistancePointToPoint(x, y, obj.X, obj.Y) <= radius + 4.0)
                    {
                        return true;
                    }
                    if (obj.HasPointer)
                    {
                        double arrowTol = Math.Max(6.0, diameter * 0.06 + 4.0);
                        if (DistancePointToSegment(x, y, obj.X, obj.Y, obj.PointerX, obj.PointerY) <= arrowTol)
                        {
                            return true;
                        }
                    }
                    return false;
                }

                default:
                    return false;
            }
        }

        private static SizeF MeasureTextBoundingSize(AnnotationObject obj)
        {
            float padX = obj.HasBackground ? 16f : 0f;
            float padY = obj.HasBackground ? 8f : 0f;

            if (obj.HasTextBoxSize && obj.Width > 0 && obj.Height > 0)
            {
                return new SizeF(obj.Width + padX, obj.Height + padY);
            }

            string text = obj.Text ?? "";
            using (Bitmap scratch = new Bitmap(1, 1, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(scratch))
            using (Font font = CommonRenderer.ResolveFont(obj.FontFamily, obj.FontSizePx))
            {
                SizeF measured = g.MeasureString(text, font);
                return new SizeF(Math.Max(8f, measured.Width + padX), Math.Max(8f, measured.Height + padY));
            }
        }

        private static bool IsPointNearPolyline(int x, int y, List<Point> pts, double tol)
        {
            if (pts == null || pts.Count == 0)
            {
                return false;
            }
            if (pts.Count == 1)
            {
                return DistancePointToPoint(x, y, pts[0].X, pts[0].Y) <= tol;
            }
            for (int i = 0; i < pts.Count - 1; i++)
            {
                if (DistancePointToSegment(x, y, pts[i].X, pts[i].Y, pts[i + 1].X, pts[i + 1].Y) <= tol)
                {
                    return true;
                }
            }
            return false;
        }

        private static double DistancePointToPoint(double px, double py, double ax, double ay)
        {
            double dx = px - ax;
            double dy = py - ay;
            return Math.Sqrt(dx * dx + dy * dy);
        }

        private static double DistancePointToSegment(double px, double py, double x1, double y1, double x2, double y2)
        {
            double dx = x2 - x1;
            double dy = y2 - y1;
            double lenSq = dx * dx + dy * dy;
            if (lenSq <= 0.0)
            {
                return DistancePointToPoint(px, py, x1, y1);
            }

            double t = ((px - x1) * dx + (py - y1) * dy) / lenSq;
            if (t < 0.0) t = 0.0;
            else if (t > 1.0) t = 1.0;

            double projX = x1 + t * dx;
            double projY = y1 + t * dy;
            return DistancePointToPoint(px, py, projX, projY);
        }

        private static List<AnnotationObject> BuildScaledRedactions(
            List<AnnotationObject> objects,
            double sx,
            double sy,
            int outW,
            int outH)
        {
            List<AnnotationObject> scaled = new List<AnnotationObject>();
            if (objects == null)
            {
                return scaled;
            }

            for (int i = 0; i < objects.Count; i++)
            {
                AnnotationObject obj = objects[i];
                if (obj == null || obj.Kind != AnnotationKind.Redact)
                {
                    continue;
                }

                int rx1 = (int)Math.Floor(obj.X * sx);
                int ry1 = (int)Math.Floor(obj.Y * sy);
                int rx2 = (int)Math.Ceiling((obj.X + obj.Width) * sx);
                int ry2 = (int)Math.Ceiling((obj.Y + obj.Height) * sy);

                if (rx1 < 0) rx1 = 0;
                if (ry1 < 0) ry1 = 0;
                if (rx2 > outW) rx2 = outW;
                if (ry2 > outH) ry2 = outH;

                int rw = Math.Max(1, rx2 - rx1);
                int rh = Math.Max(1, ry2 - ry1);
                if (rx1 + rw > outW)
                {
                    rx1 = Math.Max(0, outW - rw);
                }
                if (ry1 + rh > outH)
                {
                    ry1 = Math.Max(0, outH - rh);
                }

                AnnotationObject sr = new AnnotationObject();
                sr.Kind = AnnotationKind.Redact;
                sr.X = rx1;
                sr.Y = ry1;
                sr.Width = rw;
                sr.Height = rh;
                sr.ColorArgb = obj.ColorArgb;
                sr.ColorHex = obj.ColorHex;
                sr.Opacity = 1.0;
                scaled.Add(sr);
            }

            return scaled;
        }

        private static string ComputeBitmapSha256(Bitmap bmp)
        {
            Rectangle rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int rowBytes = bmp.Width * 4;
                byte[] buffer = new byte[8 + rowBytes * bmp.Height];
                buffer[0] = (byte)(bmp.Width & 0xFF);
                buffer[1] = (byte)((bmp.Width >> 8) & 0xFF);
                buffer[2] = (byte)((bmp.Width >> 16) & 0xFF);
                buffer[3] = (byte)((bmp.Width >> 24) & 0xFF);
                buffer[4] = (byte)(bmp.Height & 0xFF);
                buffer[5] = (byte)((bmp.Height >> 8) & 0xFF);
                buffer[6] = (byte)((bmp.Height >> 16) & 0xFF);
                buffer[7] = (byte)((bmp.Height >> 24) & 0xFF);

                for (int y = 0; y < bmp.Height; y++)
                {
                    IntPtr rowPtr = new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride);
                    Marshal.Copy(rowPtr, buffer, 8 + y * rowBytes, rowBytes);
                }

                return CryptoHash.Sha256Hex(buffer);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }
    }
}
