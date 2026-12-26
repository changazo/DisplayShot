using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using DisplayShot;
using DisplayShot.Common;
using DisplayShot.Eccentric.Core;
using Microsoft.Win32;

namespace DisplayShot.Eccentric.Ui
{
    public sealed class EccentricIpcHost : IDisposable
    {
        private readonly object _sync = new object();
        private readonly string _pipeName;
        private readonly string _executablePath;
        private readonly string _profileRoot;
        private readonly SessionManager _sessionManager;
        private readonly PinStateStore _pinStore;
        private readonly HistoryStore _historyStore;
        private readonly ArtifactLeaseStore _leaseStore;
        private readonly Control _uiMarshaler;
        private readonly PinManager _pinManager;
        private readonly Func<SessionGrant, bool> _approvalCallback;
        private readonly Dictionary<string, EccentricDocument> _documents = new Dictionary<string, EccentricDocument>(StringComparer.Ordinal);
        private readonly HashSet<string> _trackedSessionIds = new HashSet<string>(StringComparer.Ordinal);

        private LocalPipeServer _server;
        private SessionBannerForm _bannerForm;
        private string[] _humanSelectedHistoryIds;
        private Func<IList<HistoryEntry>, string[]> _historySelectionCallback;
        private bool _systemEventsHooked;
        private int _disposed;

        public Action<string> SessionStateChanged;

        public EccentricIpcHost(
            SessionManager sessionManager,
            PinStateStore pinStore,
            HistoryStore historyStore,
            ArtifactLeaseStore leaseStore,
            Func<SessionGrant, bool> approvalCallback)
            : this(
                LocalPipeIpc.BuildPipeName(null),
                "",
                "",
                sessionManager,
                pinStore,
                historyStore,
                leaseStore,
                null,
                null,
                approvalCallback)
        {
        }

        public EccentricIpcHost(
            string pipeName,
            string executablePath,
            string profileRoot,
            SessionManager sessionManager,
            PinStateStore pinStore,
            HistoryStore historyStore,
            ArtifactLeaseStore leaseStore,
            Control uiMarshaler,
            PinManager pinManager,
            Func<SessionGrant, bool> approvalCallback)
        {
            if (sessionManager == null) throw new ArgumentNullException("sessionManager");
            if (pinStore == null) throw new ArgumentNullException("pinStore");
            if (historyStore == null) throw new ArgumentNullException("historyStore");
            if (leaseStore == null) throw new ArgumentNullException("leaseStore");

            _pipeName = string.IsNullOrEmpty(pipeName) ? LocalPipeIpc.BuildPipeName(profileRoot) : pipeName;
            _executablePath = executablePath ?? "";
            _profileRoot = profileRoot ?? "";
            _sessionManager = sessionManager;
            _pinStore = pinStore;
            _historyStore = historyStore;
            _leaseStore = leaseStore;
            _uiMarshaler = uiMarshaler;
            _pinManager = pinManager;
            _approvalCallback = approvalCallback;

            if (_uiMarshaler != null)
            {
                HookSystemEvents();
            }
        }

        public string PipeName { get { return _pipeName; } }
        public string ExecutablePath { get { return _executablePath; } }
        public string ProfileRoot { get { return _profileRoot; } }
        public SessionManager SessionManager { get { return _sessionManager; } }
        public PinStateStore PinStore { get { return _pinStore; } }
        public HistoryStore HistoryStore { get { return _historyStore; } }
        public ArtifactLeaseStore LeaseStore { get { return _leaseStore; } }

        public bool IsListening
        {
            get
            {
                lock (_sync)
                {
                    return _server != null && _server.IsRunning;
                }
            }
        }

        public Func<IList<HistoryEntry>, string[]> HistorySelectionCallback
        {
            get { return _historySelectionCallback; }
            set { _historySelectionCallback = value; }
        }

        public void SetHumanSelectedHistoryIds(params string[] entryIds)
        {
            lock (_sync)
            {
                _humanSelectedHistoryIds = entryIds != null ? (string[])entryIds.Clone() : null;
            }
        }

        public void AttachBanner(SessionBannerForm banner)
        {
            lock (_sync)
            {
                _bannerForm = banner;
            }
        }

        public void Start()
        {
            if (_disposed != 0)
            {
                throw new ObjectDisposedException("EccentricIpcHost");
            }

            HookSystemEvents();

            lock (_sync)
            {
                if (_server != null)
                {
                    return;
                }
                _server = new LocalPipeServer(_pipeName, _executablePath, _profileRoot, HandleRequest);
                _server.Start();
            }
        }

        public void Stop()
        {
            LocalPipeServer srv;
            lock (_sync)
            {
                srv = _server;
                _server = null;
            }
            if (srv != null)
            {
                srv.Dispose();
            }
        }

        public bool HasAnyActiveSession()
        {
            return GetActiveSessionIds().Count > 0;
        }

        public List<string> GetActiveSessionIds()
        {
            List<string> active = new List<string>();
            List<string> trackedCopy;
            lock (_sync)
            {
                trackedCopy = new List<string>(_trackedSessionIds);
            }

            for (int i = 0; i < trackedCopy.Count; i++)
            {
                SessionGrant grant;
                string code, err;
                if (_sessionManager.TryValidateActiveGrant(trackedCopy[i], null, DateTime.UtcNow, out grant, out code, out err))
                {
                    active.Add(trackedCopy[i]);
                }
            }
            return active;
        }

        public int RevokeAllActiveSessions(string reason)
        {
            _sessionManager.RevokeAllOnDesktopLockOrExit(reason);
            int closedPins = 0;
            List<string> trackedCopy;
            lock (_sync)
            {
                trackedCopy = new List<string>(_trackedSessionIds);
            }
            for (int i = 0; i < trackedCopy.Count; i++)
            {
                closedPins += _pinStore.CloseAllForSession(trackedCopy[i]);
                DisposeDocumentsForSession(trackedCopy[i]);
            }
            SyncPinUi();
            UpdateBannerOnUiThread(null, null, false);
            NotifySessionStateChanged(null);
            return closedPins;
        }

        public void HandleSystemSessionSwitch(SessionSwitchReason reason)
        {
            if (reason == SessionSwitchReason.SessionLock
                || reason == SessionSwitchReason.ConsoleDisconnect
                || reason == SessionSwitchReason.RemoteDisconnect
                || reason == SessionSwitchReason.SessionLogoff)
            {
                RevokeAllActiveSessions("Desktop locked or session switched");
            }
        }

        public JsonValue HandleRequest(JsonValue request)
        {
            if (_disposed != 0)
            {
                return LocalPipeIpc.BuildErrorResponse(
                    null,
                    ErrorCodes.CANCELLED,
                    null,
                    "IPC host is disposed.",
                    _executablePath,
                    _profileRoot);
            }

            string reqId = GetOptionalString(request, "requestId");

            string hsCode, hsErr;
            if (!LocalPipeIpc.TryValidateHandshake(request, _executablePath, _profileRoot, false, out hsCode, out hsErr))
            {
                return LocalPipeIpc.BuildErrorResponse(reqId, hsCode, hsCode, hsErr, _executablePath, _profileRoot);
            }

            JsonValue schemaVal = request.Get("schemaVersion");
            if (schemaVal != null && schemaVal.Kind != JsonKind.Null)
            {
                if (schemaVal.Kind != JsonKind.String || !string.Equals(schemaVal.StringValue, "1.0", StringComparison.Ordinal))
                {
                    return ErrorResp(reqId, ErrorCodes.VERSION_MISMATCH, ErrorCodes.VERSION_MISMATCH, "Unsupported request schemaVersion; expected '1.0'.");
                }
            }

            string command = GetOptionalString(request, "command");
            if (string.IsNullOrEmpty(command))
            {
                return ErrorResp(reqId, ErrorCodes.INVALID_ARGUMENT, null, "IPC request requires non-empty string 'command'.");
            }

            JsonValue parameters = request.Get("parameters");
            if (parameters == null || parameters.Kind == JsonKind.Null)
            {
                parameters = JsonValue.Object();
            }
            else if (parameters.Kind != JsonKind.Object)
            {
                return ErrorResp(reqId, ErrorCodes.INVALID_ARGUMENT, null, "IPC request 'parameters' must be a JSON object.");
            }

            string sessionId = GetOptionalString(request, "sessionId");
            if (string.IsNullOrEmpty(sessionId))
            {
                sessionId = GetOptionalString(parameters, "sessionId");
            }

            CommandEnvelope env;
            switch (command)
            {
                case "session.request":
                    env = HandleSessionRequest(reqId, request, parameters);
                    break;
                case "session.status":
                    env = HandleSessionStatus(reqId, sessionId);
                    break;
                case "session.end":
                    env = HandleSessionEnd(reqId, sessionId, parameters);
                    break;

                case "document.import":
                    env = HandleDocumentImport(reqId, sessionId, parameters);
                    break;
                case "document.info":
                    env = HandleDocumentInfo(reqId, sessionId, parameters);
                    break;
                case "document.apply":
                    env = HandleDocumentApply(reqId, sessionId, parameters);
                    break;
                case "document.undo":
                    env = HandleDocumentUndo(reqId, sessionId, parameters);
                    break;
                case "document.redo":
                    env = HandleDocumentRedo(reqId, sessionId, parameters);
                    break;
                case "document.render":
                case "image.export":
                    env = HandleDocumentRender(reqId, sessionId, parameters);
                    break;
                case "document.close":
                    env = HandleDocumentClose(reqId, sessionId, parameters);
                    break;

                case "pin.create":
                    env = HandlePinCreate(reqId, sessionId, parameters);
                    break;
                case "pin.list":
                    env = HandlePinList(reqId, sessionId);
                    break;
                case "pin.update":
                    env = HandlePinUpdate(reqId, sessionId, parameters);
                    break;
                case "pin.show":
                    env = HandlePinShowHide(reqId, sessionId, parameters, true);
                    break;
                case "pin.hide":
                    env = HandlePinShowHide(reqId, sessionId, parameters, false);
                    break;
                case "pin.close":
                    env = HandlePinClose(reqId, sessionId, parameters);
                    break;

                case "history.select":
                    env = HandleHistorySelect(reqId, sessionId);
                    break;
                case "history.open":
                    env = HandleHistoryOpen(reqId, sessionId, parameters);
                    break;
                case "history.keep":
                    env = HandleHistoryKeep(reqId, sessionId, parameters);
                    break;
                case "history.delete":
                    env = HandleHistoryDelete(reqId, sessionId, parameters);
                    break;

                case "redact.apply":
                    env = HandleRedactApply(reqId, sessionId, parameters);
                    break;

                case "job.status":
                    env = HandleJobStatus(reqId, sessionId, parameters);
                    break;
                case "job.wait":
                    env = HandleJobWait(reqId, sessionId, parameters);
                    break;
                case "job.cancel":
                    env = HandleJobCancel(reqId, sessionId, parameters);
                    break;

                default:
                    env = CommandEnvelope.Error(
                        reqId,
                        EditionProfile.Eccentric,
                        ErrorCodes.UNKNOWN_COMMAND,
                        ErrorCodes.UNKNOWN_COMMAND,
                        "Unknown Eccentric IPC command '" + command + "'.");
                    break;
            }

            JsonValue json = env.ToJson();
            return LocalPipeIpc.EnsureHandshakeFields(json, _executablePath, _profileRoot);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            UnhookSystemEvents();
            Stop();
            RevokeAllActiveSessions("Application exiting");

            List<EccentricDocument> docsCopy;
            lock (_sync)
            {
                docsCopy = new List<EccentricDocument>(_documents.Values);
                _documents.Clear();
            }
            for (int i = 0; i < docsCopy.Count; i++)
            {
                try { docsCopy[i].Dispose(); }
                catch (Exception) { }
            }
        }

        // ------------------------------------------------------------------------------------------
        // Session Handlers

        private CommandEnvelope HandleSessionRequest(string reqId, JsonValue request, JsonValue parameters)
        {
            string callerLabel = GetOptionalString(parameters, "callerLabel");
            if (string.IsNullOrEmpty(callerLabel)) callerLabel = GetOptionalString(parameters, "label");
            string workspaceRoot = GetOptionalString(parameters, "workspaceRoot");
            if (string.IsNullOrEmpty(workspaceRoot)) workspaceRoot = GetOptionalString(parameters, "workspace");
            string[] requestedActions = GetStringArray(parameters, "requestedActions");
            if (requestedActions == null)
            {
                requestedActions = GetStringArray(parameters, "allowedActions");
            }

            bool allowScopedRefresh = GetOptionalBool(parameters, "allowScopedRefresh", false)
                || GetOptionalBool(parameters, "allowRefresh", false);
            int? requestedMinutes = GetOptionalInt(parameters, "requestedMinutes");
            if (!requestedMinutes.HasValue)
            {
                requestedMinutes = GetOptionalInt(parameters, "durationMinutes");
            }
            if (!requestedMinutes.HasValue)
            {
                requestedMinutes = GetOptionalInt(parameters, "minutes");
            }
            int? requestedMaxRefreshes = GetOptionalInt(parameters, "requestedMaxRefreshes");
            if (!requestedMaxRefreshes.HasValue)
            {
                requestedMaxRefreshes = GetOptionalInt(parameters, "maxRefreshes");
            }
            int? requestedMaxPins = GetOptionalInt(parameters, "requestedMaxPins");
            if (!requestedMaxPins.HasValue)
            {
                requestedMaxPins = GetOptionalInt(parameters, "maxPins");
            }

            string msgExe = GetOptionalString(request, "executablePath");
            string msgProfile = GetOptionalString(request, "profileRoot");

            SessionGrant grant;
            string code, error;
            if (!_sessionManager.RequestSession(
                callerLabel,
                workspaceRoot,
                requestedActions,
                allowScopedRefresh,
                requestedMinutes,
                requestedMaxRefreshes,
                requestedMaxPins,
                msgExe,
                msgProfile,
                out grant,
                out code,
                out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            lock (_sync)
            {
                _trackedSessionIds.Add(grant.SessionId);
            }

            if (_approvalCallback != null)
            {
                bool approved = false;
                try
                {
                    approved = _approvalCallback(grant);
                }
                catch (Exception ex)
                {
                    _sessionManager.DenyOrCancelPendingSession(grant.SessionId, false);
                    return ErrorEnv(reqId, ErrorCodes.INTERNAL_ERROR, null, "Session approval callback failed: " + ex.Message);
                }

                if (!approved)
                {
                    _sessionManager.DenyOrCancelPendingSession(grant.SessionId, true);
                    return ErrorEnv(reqId, ErrorCodes.APPROVAL_DENIED, ErrorCodes.APPROVAL_DENIED, "Session request was denied.");
                }

                int durMin = SessionManager.DefaultSessionMinutes;
                if (grant.ExpiresAtUtc > grant.CreatedAtUtc)
                {
                    int calc = (int)Math.Round((grant.ExpiresAtUtc - grant.CreatedAtUtc).TotalMinutes);
                    if (calc >= 1 && calc <= SessionManager.MaxSessionMinutes) durMin = calc;
                }

                string[] actArr = new List<string>(grant.AllowedActions).ToArray();
                if (!_sessionManager.ApproveSession(
                    grant.SessionId,
                    actArr,
                    grant.AllowScopedRefresh,
                    durMin,
                    grant.MaxRefreshes,
                    grant.MaxPins,
                    grant.WorkspaceRoot,
                    out code,
                    out error))
                {
                    return ErrorEnv(reqId, code, null, error);
                }
            }
            else if (_uiMarshaler != null)
            {
                bool timedOut = false;
                bool approved = false;
                string[] approvedActions = null;
                bool approvedRefresh = false;
                int approvedDur = SessionManager.DefaultSessionMinutes;
                int approvedMaxRef = SessionManager.DefaultMaxRefreshes;
                int approvedMaxPins = SessionManager.DefaultMaxPins;

                RunOnUiThread(delegate
                {
                    using (SessionConsentDialog dlg = new SessionConsentDialog(grant))
                    {
                        DialogResult dr = dlg.ShowDialog();
                        timedOut = dlg.TimedOut;
                        approved = dr == DialogResult.OK;
                        if (approved)
                        {
                            approvedActions = dlg.ApprovedActions;
                            approvedRefresh = dlg.ApprovedAllowScopedRefresh;
                            approvedDur = dlg.ApprovedDurationMinutes;
                            approvedMaxRef = dlg.ApprovedMaxRefreshes;
                            approvedMaxPins = dlg.ApprovedMaxPins;
                        }
                    }
                });

                if (timedOut)
                {
                    _sessionManager.DenyOrCancelPendingSession(grant.SessionId, false);
                    return ErrorEnv(reqId, ErrorCodes.TIMEOUT, ErrorCodes.TIMEOUT, "Session consent prompt timed out.");
                }
                if (!approved)
                {
                    _sessionManager.DenyOrCancelPendingSession(grant.SessionId, true);
                    return ErrorEnv(reqId, ErrorCodes.APPROVAL_DENIED, ErrorCodes.APPROVAL_DENIED, "User denied live session request.");
                }

                if (!_sessionManager.ApproveSession(
                    grant.SessionId,
                    approvedActions,
                    approvedRefresh,
                    approvedDur,
                    approvedMaxRef,
                    approvedMaxPins,
                    grant.WorkspaceRoot,
                    out code,
                    out error))
                {
                    return ErrorEnv(reqId, code, null, error);
                }
            }
            else
            {
                _sessionManager.DenyOrCancelPendingSession(grant.SessionId, false);
                return ErrorEnv(reqId, ErrorCodes.APPROVAL_DENIED, ErrorCodes.APPROVAL_DENIED, "No UI consent handler or approval callback available.");
            }

            JsonValue statusJson;
            if (!_sessionManager.GetSessionStatus(grant.SessionId, DateTime.UtcNow, out statusJson, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            UpdateBannerOnUiThread(grant.SessionId, grant.CallerLabel, true);
            NotifySessionStateChanged(grant.SessionId);

            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Live session approved.", statusJson);
        }

        private CommandEnvelope HandleSessionStatus(string reqId, string sessionId)
        {
            JsonValue statusJson;
            string code, error;
            if (!_sessionManager.GetSessionStatus(sessionId, DateTime.UtcNow, out statusJson, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            JsonValue isActiveVal = statusJson.Get("isActive");
            if (isActiveVal != null && isActiveVal.Kind == JsonKind.Bool && !isActiveVal.BoolValue)
            {
                _pinStore.CloseAllForSession(sessionId);
                SyncPinUi();
                UpdateBannerOnUiThread(null, null, false);
            }

            int activePins = _pinStore.ListPins(PinOwnerKind.AgentSession, sessionId).Count;
            statusJson.Set("activePins", JsonValue.FromInt(activePins));
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Session status retrieved.", statusJson);
        }

        private CommandEnvelope HandleSessionEnd(string reqId, string sessionId, JsonValue parameters)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "sessionId is required.");
            }

            string reason = GetOptionalString(parameters, "reason");
            if (!_sessionManager.EndSession(sessionId, reason))
            {
                return ErrorEnv(reqId, ErrorCodes.SESSION_EXPIRED, null, "Session '" + sessionId + "' was not found.");
            }

            int closedPins = _pinStore.CloseAllForSession(sessionId);
            DisposeDocumentsForSession(sessionId);
            SyncPinUi();
            UpdateBannerOnUiThread(null, null, false);
            NotifySessionStateChanged(sessionId);

            JsonValue data = JsonValue.Object();
            data.Set("sessionId", JsonValue.FromString(sessionId));
            data.Set("ended", JsonValue.FromBool(true));
            data.Set("closedPins", JsonValue.FromInt(closedPins));
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Session ended.", data);
        }

        // ------------------------------------------------------------------------------------------
        // Document Handlers

        private CommandEnvelope HandleDocumentImport(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "document.import", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string rawPath = GetOptionalString(parameters, "path");
            if (string.IsNullOrEmpty(rawPath)) rawPath = GetOptionalString(parameters, "sourcePath");
            if (string.IsNullOrEmpty(rawPath)) rawPath = GetOptionalString(parameters, "imagePath");
            if (string.IsNullOrEmpty(rawPath)) rawPath = GetOptionalString(parameters, "input");
            if (string.IsNullOrEmpty(rawPath))
            {
                return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "document.import requires string 'path'.");
            }

            string resolvedPath;
            string pathErr;
            if (!PathSafety.TryValidateWithinRoot(grant.WorkspaceRoot, rawPath, out resolvedPath, out pathErr))
            {
                return ErrorEnv(reqId, ErrorCodes.PATH_OUT_OF_SCOPE, ErrorCodes.PATH_OUT_OF_SCOPE, "Import path outside session workspace: " + pathErr);
            }

            Bitmap bmp;
            ImageHeaderInfo header;
            if (!ImageFileCodec.TryLoadBitmapBounded(resolvedPath, out bmp, out header, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            EccentricDocument doc;
            try
            {
                string requestedDocId = GetOptionalString(parameters, "documentId");
                bool sourceSensitive = GetOptionalBool(parameters, "sourceSensitive", false);

                if (!string.IsNullOrEmpty(requestedDocId))
                {
                    lock (_sync)
                    {
                        if (_documents.ContainsKey(requestedDocId))
                        {
                            return ErrorEnv(reqId, ErrorCodes.DUPLICATE_KEY, ErrorCodes.DUPLICATE_KEY, "Document '" + requestedDocId + "' already exists.");
                        }
                    }
                }

                doc = new EccentricDocument(bmp, requestedDocId, null, sourceSensitive, grant.SessionId);
            }
            finally
            {
                bmp.Dispose();
            }

            lock (_sync)
            {
                _documents[doc.DocumentId] = doc;
            }
            lock (_sessionManager)
            {
                grant.OwnedDocumentIds.Add(doc.DocumentId);
            }

            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Document imported.", doc.ToInfoJson());
        }

        private CommandEnvelope HandleDocumentInfo(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            EccentricDocument doc;
            string code, error;
            if (!TryResolveSessionDocument(sessionId, "document.info", parameters, out grant, out doc, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            JsonValue info = doc.ToInfoJson();
            if (GetOptionalBool(parameters, "includeObjects", false))
            {
                List<AnnotationObject> objs = doc.Objects;
                JsonValue arr = JsonValue.Array();
                for (int i = 0; i < objs.Count; i++)
                {
                    arr.Add(objs[i].ToJson());
                }
                info.Set("objects", arr);
            }

            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Document info retrieved.", info);
        }

        private CommandEnvelope HandleDocumentApply(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            EccentricDocument doc;
            string code, error;
            if (!TryResolveSessionDocument(sessionId, "document.apply", parameters, out grant, out doc, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            int? expectedRevision = GetOptionalInt(parameters, "expectedRevision");
            if (!expectedRevision.HasValue)
            {
                return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "document.apply requires integer 'expectedRevision'.");
            }

            JsonValue ops = parameters.Get("operations");
            string opReqId = GetOptionalString(parameters, "requestId");
            if (string.IsNullOrEmpty(opReqId))
            {
                opReqId = reqId;
            }

            List<string> affectedIds;
            bool replayed;
            if (!doc.ApplyAgentBatch(expectedRevision.Value, opReqId, ops, out affectedIds, out replayed, out code, out error))
            {
                string subcode = (error != null && error.IndexOf("Duplicate requestId", StringComparison.OrdinalIgnoreCase) >= 0)
                    ? ErrorCodes.DUPLICATE_REQUEST_MISMATCH
                    : null;
                return ErrorEnv(reqId, code, subcode, error);
            }

            if (!replayed)
            {
                RefreshFollowingPinsForDocument(grant.SessionId, doc);
            }

            JsonValue data = doc.ToInfoJson();
            JsonValue affArr = JsonValue.Array();
            for (int i = 0; i < affectedIds.Count; i++)
            {
                affArr.Add(JsonValue.FromString(affectedIds[i]));
            }
            data.Set("affectedIds", affArr);
            data.Set("replayedIdempotent", JsonValue.FromBool(replayed));

            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Document batch applied.", data);
        }

        private CommandEnvelope HandleDocumentUndo(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            EccentricDocument doc;
            string code, error;
            if (!TryResolveSessionDocument(sessionId, "document.undo", parameters, out grant, out doc, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            int? expectedRev = GetOptionalInt(parameters, "expectedRevision");
            if (!doc.Undo(expectedRev, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            RefreshFollowingPinsForDocument(grant.SessionId, doc);
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Document undo applied.", doc.ToInfoJson());
        }

        private CommandEnvelope HandleDocumentRedo(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            EccentricDocument doc;
            string code, error;
            if (!TryResolveSessionDocument(sessionId, "document.redo", parameters, out grant, out doc, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            int? expectedRev = GetOptionalInt(parameters, "expectedRevision");
            if (!doc.Redo(expectedRev, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            RefreshFollowingPinsForDocument(grant.SessionId, doc);
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Document redo applied.", doc.ToInfoJson());
        }

        private CommandEnvelope HandleDocumentRender(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            EccentricDocument doc;
            string code, error;
            if (!TryResolveSessionDocument(sessionId, "document.render", parameters, out grant, out doc, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string outputPath = GetOptionalString(parameters, "outputPath");
            if (string.IsNullOrEmpty(outputPath)) outputPath = GetOptionalString(parameters, "output");
            string mode = GetOptionalString(parameters, "mode");
            bool isPreview = GetOptionalBool(parameters, "preview", false)
                || string.Equals(mode, "preview", StringComparison.OrdinalIgnoreCase);
            int maxSide = GetOptionalInt(parameters, "maxSide") ?? ResourceBudgets.DefaultPreviewMaxSide;
            string format = GetOptionalString(parameters, "format");
            int jpegQuality = GetOptionalInt(parameters, "jpegQuality") ?? (GetOptionalInt(parameters, "quality") ?? 92);
            bool allowOverwrite = GetOptionalBool(parameters, "allowOverwrite", false)
                || GetOptionalBool(parameters, "overwrite", false);
            bool stripMetadata = GetOptionalBool(parameters, "stripMetadata", true);

            ArtifactReceipt receipt;
            List<string> warnings;

            if (!string.IsNullOrEmpty(outputPath))
            {
                string resolvedOut;
                string pathErr;
                if (!PathSafety.TryValidateWithinRoot(grant.WorkspaceRoot, outputPath, out resolvedOut, out pathErr))
                {
                    return ErrorEnv(reqId, ErrorCodes.PATH_OUT_OF_SCOPE, ErrorCodes.PATH_OUT_OF_SCOPE, "Render output path outside session workspace: " + pathErr);
                }

                if (!doc.ExportFlattened(
                    resolvedOut,
                    format,
                    jpegQuality,
                    allowOverwrite,
                    stripMetadata,
                    false,
                    out receipt,
                    out warnings,
                    out code,
                    out error))
                {
                    return ErrorEnv(reqId, code, null, error);
                }
            }
            else if (isPreview)
            {
                Bitmap previewBmp;
                SourceToOutputTransform transform;
                doc.RenderPreview(maxSide, out previewBmp, out transform, out warnings);
                try
                {
                    if (!CreateLeasedReceiptFromBitmap(previewBmp, doc.Revision, transform, false, out receipt, out code, out error))
                    {
                        return ErrorEnv(reqId, code, null, error);
                    }
                }
                finally
                {
                    previewBmp.Dispose();
                }
            }
            else
            {
                using (EccentricRenderResult rr = doc.RenderFinal())
                {
                    warnings = new List<string>(rr.Warnings);
                    if (!CreateLeasedReceiptFromBitmap(rr.Image, doc.Revision, rr.Transform, false, out receipt, out code, out error))
                    {
                        return ErrorEnv(reqId, code, null, error);
                    }
                }
            }

            JsonValue receiptJson = receipt.ToJson();
            JsonValue data = JsonValue.Object();
            data.Set("documentId", JsonValue.FromString(doc.DocumentId));
            data.Set("revision", JsonValue.FromInt(doc.Revision));
            data.Set("mode", JsonValue.FromString(isPreview ? "preview" : "full"));
            data.Set("transform", receiptJson.Get("transform"));
            data.Set("artifact", receiptJson);

            List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
            arts.Add(receipt);
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Document rendered.", data, arts, warnings);
        }

        private CommandEnvelope HandleDocumentClose(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            EccentricDocument doc;
            string code, error;
            if (!TryResolveSessionDocument(sessionId, "document.close", parameters, out grant, out doc, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string docId = doc.DocumentId;
            lock (_sync)
            {
                _documents.Remove(docId);
            }
            lock (_sessionManager)
            {
                grant.OwnedDocumentIds.Remove(docId);
            }
            doc.Dispose();

            JsonValue data = JsonValue.Object();
            data.Set("documentId", JsonValue.FromString(docId));
            data.Set("closed", JsonValue.FromBool(true));
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Document closed.", data);
        }

        // ------------------------------------------------------------------------------------------
        // Pin Handlers

        private CommandEnvelope HandlePinCreate(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "pin.create", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            int activeAgentPins = _pinStore.ListPins(PinOwnerKind.AgentSession, grant.SessionId).Count;
            if (activeAgentPins >= grant.MaxPins)
            {
                return ErrorEnv(
                    reqId,
                    ErrorCodes.LIMIT_EXCEEDED,
                    null,
                    string.Format(
                        CultureInfo.InvariantCulture,
                        "Agent session '{0}' has reached its approved maximum of {1} pins.",
                        grant.SessionId,
                        grant.MaxPins));
            }

            string rawKind = GetOptionalString(parameters, "kind");
            PinKind kind = PinKind.Image;
            if (!string.IsNullOrEmpty(rawKind))
            {
                string lk = rawKind.Trim().ToLowerInvariant();
                if (lk == "image") kind = PinKind.Image;
                else if (lk == "text_card" || lk == "text") kind = PinKind.TextCard;
                else if (lk == "color_swatch" || lk == "swatch") kind = PinKind.ColorSwatch;
                else return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "Unsupported pin kind '" + rawKind + "'.");
            }

            string docId = GetOptionalString(parameters, "documentId");
            int docRev = GetOptionalInt(parameters, "documentRevision") ?? 0;
            string imagePath = GetOptionalString(parameters, "imagePath");
            if (string.IsNullOrEmpty(imagePath)) imagePath = GetOptionalString(parameters, "path");
            string textContent = GetOptionalString(parameters, "textContent");
            if (textContent == null) textContent = GetOptionalString(parameters, "text");
            string swatchHex = GetOptionalString(parameters, "swatchColorHex");
            if (string.IsNullOrEmpty(swatchHex)) swatchHex = GetOptionalString(parameters, "color");

            string rawFollow = GetOptionalString(parameters, "followMode");
            PinFollowMode followMode = string.Equals(rawFollow, "follow_session", StringComparison.OrdinalIgnoreCase)
                ? PinFollowMode.FollowSession
                : PinFollowMode.StaticSnapshot;
            bool explicitFollowOptIn = followMode == PinFollowMode.FollowSession && grant.AllowScopedRefresh;

            string resolvedImagePath = null;
            int origW = 0;
            int origH = 0;

            if (kind == PinKind.Image)
            {
                if (!string.IsNullOrEmpty(imagePath))
                {
                    if (!ValidatePathInWorkspaceOrLease(grant.WorkspaceRoot, imagePath, out resolvedImagePath, out error))
                    {
                        return ErrorEnv(reqId, ErrorCodes.PATH_OUT_OF_SCOPE, ErrorCodes.PATH_OUT_OF_SCOPE, error);
                    }
                    ImageHeaderInfo hdr;
                    if (!ImageFileCodec.TryInspectHeader(resolvedImagePath, out hdr, out code, out error))
                    {
                        return ErrorEnv(reqId, code, null, error);
                    }
                    origW = hdr.WidthPx;
                    origH = hdr.HeightPx;
                }
                else if (!string.IsNullOrEmpty(docId))
                {
                    EccentricDocument doc;
                    if (!TryLookupSessionDocument(grant, docId, out doc, out code, out error))
                    {
                        return ErrorEnv(reqId, code, null, error);
                    }
                    using (EccentricRenderResult rr = doc.RenderFinal())
                    {
                        ArtifactReceipt receipt;
                        if (!CreateLeasedReceiptFromBitmap(rr.Image, doc.Revision, rr.Transform, false, out receipt, out code, out error))
                        {
                            return ErrorEnv(reqId, code, null, error);
                        }
                        resolvedImagePath = receipt.Path;
                        docRev = doc.Revision;
                        origW = rr.Image.Width;
                        origH = rr.Image.Height;
                    }
                }
                else
                {
                    return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "Image pin requires 'imagePath' or 'documentId'.");
                }
            }
            else if (kind == PinKind.TextCard)
            {
                origW = 320;
                origH = 180;
            }
            else
            {
                origW = 280;
                origH = 120;
            }

            IntRect bounds;
            if (!TryParseOptionalBounds(parameters, origW > 0 ? origW : 320, origH > 0 ? origH : 200, out bounds, out error))
            {
                return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, error);
            }

            PinRecord created;
            if (!_pinStore.CreatePin(
                kind,
                PinOwnerKind.AgentSession,
                grant.SessionId,
                docId,
                docRev,
                followMode,
                explicitFollowOptIn,
                resolvedImagePath,
                textContent,
                swatchHex,
                bounds,
                origW,
                origH,
                out created,
                out code,
                out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            SyncPinUi();
            RefreshBannerOnUiThread();

            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Pin created without focus steal.", created.ToJson());
        }

        private CommandEnvelope HandlePinList(string reqId, string sessionId)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "pin.list", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            List<PinRecord> pins = _pinStore.ListPins(PinOwnerKind.AgentSession, grant.SessionId);
            JsonValue arr = JsonValue.Array();
            for (int i = 0; i < pins.Count; i++)
            {
                arr.Add(pins[i].ToJson());
            }

            JsonValue data = JsonValue.Object();
            data.Set("pins", arr);
            data.Set("count", JsonValue.FromInt(pins.Count));
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Session pins listed.", data);
        }

        private CommandEnvelope HandlePinUpdate(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "pin.update", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string pinId = GetOptionalString(parameters, "pinId");
            if (string.IsNullOrEmpty(pinId))
            {
                return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "pin.update requires 'pinId'.");
            }

            IntRect? newBounds = null;
            JsonValue bVal = parameters.Get("bounds");
            if (bVal != null && bVal.Kind != JsonKind.Null)
            {
                IntRect parsedBounds;
                if (!TryParseBoundsObject(bVal, out parsedBounds, out error))
                {
                    return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, error);
                }
                newBounds = parsedBounds;
            }

            double? opacity = GetOptionalDouble(parameters, "opacity");
            double? zoom = GetOptionalDouble(parameters, "zoom");
            bool? visible = GetOptionalNullableBool(parameters, "visible");
            bool? clickThrough = GetOptionalNullableBool(parameters, "clickThrough");
            int? newDocRev = GetOptionalInt(parameters, "documentRevision");
            string newImgPath = GetOptionalString(parameters, "imagePath");
            if (string.IsNullOrEmpty(newImgPath)) newImgPath = GetOptionalString(parameters, "path");

            string resolvedImgPath = null;
            if (!string.IsNullOrEmpty(newImgPath))
            {
                if (!ValidatePathInWorkspaceOrLease(grant.WorkspaceRoot, newImgPath, out resolvedImgPath, out error))
                {
                    return ErrorEnv(reqId, ErrorCodes.PATH_OUT_OF_SCOPE, ErrorCodes.PATH_OUT_OF_SCOPE, error);
                }
            }

            PinRecord updated;
            if (!_pinStore.TryUpdatePin(
                pinId,
                PinOwnerKind.AgentSession,
                grant.SessionId,
                newBounds,
                opacity,
                zoom,
                visible,
                clickThrough,
                newDocRev,
                resolvedImgPath,
                out updated,
                out code,
                out error))
            {
                return ErrorEnv(reqId, code, code == ErrorCodes.PIN_CLOSED || code == ErrorCodes.NOT_OWNER ? code : null, error);
            }

            SyncPinUi();
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Pin updated.", updated.ToJson());
        }

        private CommandEnvelope HandlePinShowHide(string reqId, string sessionId, JsonValue parameters, bool show)
        {
            string action = show ? "pin.show" : "pin.hide";
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, action, DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string pinId = GetOptionalString(parameters, "pinId");
            if (!string.IsNullOrEmpty(pinId))
            {
                PinRecord updated;
                if (!_pinStore.TryUpdatePin(
                    pinId,
                    PinOwnerKind.AgentSession,
                    grant.SessionId,
                    null,
                    null,
                    null,
                    show,
                    null,
                    null,
                    null,
                    out updated,
                    out code,
                    out error))
                {
                    return ErrorEnv(reqId, code, code == ErrorCodes.PIN_CLOSED || code == ErrorCodes.NOT_OWNER ? code : null, error);
                }

                SyncPinUi();
                return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, show ? "Pin shown." : "Pin hidden.", updated.ToJson());
            }

            int updatedCount = _pinStore.SetAllVisible(show, PinOwnerKind.AgentSession, grant.SessionId);
            SyncPinUi();

            JsonValue data = JsonValue.Object();
            data.Set("visible", JsonValue.FromBool(show));
            data.Set("updatedCount", JsonValue.FromInt(updatedCount));
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, show ? "Session pins shown." : "Session pins hidden.", data);
        }

        private CommandEnvelope HandlePinClose(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "pin.close", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string pinId = GetOptionalString(parameters, "pinId");
            if (string.IsNullOrEmpty(pinId))
            {
                return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "pin.close requires 'pinId'.");
            }

            if (!_pinStore.ClosePin(pinId, PinOwnerKind.AgentSession, grant.SessionId, out code, out error))
            {
                return ErrorEnv(reqId, code, code == ErrorCodes.PIN_CLOSED || code == ErrorCodes.NOT_OWNER ? code : null, error);
            }

            SyncPinUi();
            RefreshBannerOnUiThread();

            JsonValue data = JsonValue.Object();
            data.Set("pinId", JsonValue.FromString(pinId));
            data.Set("closed", JsonValue.FromBool(true));
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Pin closed.", data);
        }

        // ------------------------------------------------------------------------------------------
        // History Handlers

        private CommandEnvelope HandleHistorySelect(string reqId, string sessionId)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "history.select", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string[] selectedIds = null;
            bool hasSelectionSource = false;

            string[] presetIds;
            lock (_sync)
            {
                presetIds = _humanSelectedHistoryIds != null ? (string[])_humanSelectedHistoryIds.Clone() : null;
            }

            if (presetIds != null)
            {
                selectedIds = presetIds;
                hasSelectionSource = true;
            }
            else if (_historySelectionCallback != null)
            {
                hasSelectionSource = true;
                List<HistoryEntry> available = _historyStore.ListForHumanUi();
                selectedIds = _historySelectionCallback(available);
                if (selectedIds == null)
                {
                    return ErrorEnv(reqId, ErrorCodes.CANCELLED, null, "History selection was cancelled.");
                }
            }
            else if (_uiMarshaler != null)
            {
                hasSelectionSource = true;
                bool confirmed = false;
                List<HistoryEntry> available = _historyStore.ListForHumanUi();
                RunOnUiThread(delegate
                {
                    using (HistorySelectDialog dlg = new HistorySelectDialog(available))
                    {
                        if (dlg.ShowDialog() == DialogResult.OK)
                        {
                            confirmed = true;
                            selectedIds = dlg.SelectedEntryIds;
                        }
                    }
                });

                if (!confirmed)
                {
                    return ErrorEnv(reqId, ErrorCodes.CANCELLED, null, "User cancelled history selection.");
                }
            }

            if (!hasSelectionSource)
            {
                return ErrorEnv(reqId, ErrorCodes.APPROVAL_REQUIRED, null, "No human history selection has been made.");
            }

            List<HistoryEntry> selected = _historyStore.SelectEntriesForAgent(selectedIds);
            JsonValue arr = JsonValue.Array();
            JsonValue idArr = JsonValue.Array();
            for (int i = 0; i < selected.Count; i++)
            {
                arr.Add(selected[i].ToJson());
                idArr.Add(JsonValue.FromString(selected[i].EntryId));
            }

            JsonValue data = JsonValue.Object();
            data.Set("entries", arr);
            data.Set("selectedIds", idArr);
            data.Set("count", JsonValue.FromInt(selected.Count));
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Human-selected history entries returned.", data);
        }

        private CommandEnvelope HandleHistoryOpen(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "history.open", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string entryId = GetOptionalString(parameters, "entryId");
            if (string.IsNullOrEmpty(entryId))
            {
                return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "history.open requires 'entryId'.");
            }

            List<HistoryEntry> found = _historyStore.SelectEntriesForAgent(new string[] { entryId });
            if (found.Count == 0)
            {
                return ErrorEnv(reqId, ErrorCodes.STALE_HANDLE, null, "History entry '" + entryId + "' was not found.");
            }

            HistoryEntry entry = found[0];
            if (string.IsNullOrEmpty(entry.ImagePath) || !File.Exists(entry.ImagePath))
            {
                return ErrorEnv(reqId, ErrorCodes.IO_ERROR, null, "History image file does not exist on disk.");
            }

            Bitmap bmp;
            ImageHeaderInfo hdr;
            if (!ImageFileCodec.TryLoadBitmapBounded(entry.ImagePath, out bmp, out hdr, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            EccentricDocument doc;
            try
            {
                doc = new EccentricDocument(bmp, null, entry.Sha256, entry.Redacted, grant.SessionId);
            }
            finally
            {
                bmp.Dispose();
            }

            lock (_sync)
            {
                _documents[doc.DocumentId] = doc;
            }
            lock (_sessionManager)
            {
                grant.OwnedDocumentIds.Add(doc.DocumentId);
            }

            JsonValue data = doc.ToInfoJson();
            data.Set("entryId", JsonValue.FromString(entry.EntryId));
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "History entry opened into live document.", data);
        }

        private CommandEnvelope HandleHistoryKeep(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "history.keep", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string entryId = GetOptionalString(parameters, "entryId");
            if (string.IsNullOrEmpty(entryId))
            {
                return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "history.keep requires 'entryId'.");
            }

            HistoryEntry kept;
            if (!_historyStore.KeepEntry(entryId, out kept, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            JsonValue data = JsonValue.Object();
            data.Set("entry", kept.ToJson());
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "History entry kept.", data);
        }

        private CommandEnvelope HandleHistoryDelete(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "history.delete", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string entryId = GetOptionalString(parameters, "entryId");
            if (string.IsNullOrEmpty(entryId))
            {
                return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "history.delete requires 'entryId'.");
            }

            bool allowDeleteKept = GetOptionalBool(parameters, "allowDeleteKept", false);
            if (allowDeleteKept && _uiMarshaler != null && _approvalCallback == null)
            {
                bool confirmed = false;
                RunOnUiThread(delegate
                {
                    confirmed = MessageBox.Show(
                        "Delete user-kept history item '" + entryId + "' permanently?",
                        EditionProfile.Eccentric.DisplayName,
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Warning) == DialogResult.Yes;
                });
                allowDeleteKept = confirmed;
            }

            if (!_historyStore.DeleteEntry(entryId, allowDeleteKept, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            JsonValue data = JsonValue.Object();
            data.Set("entryId", JsonValue.FromString(entryId));
            data.Set("deleted", JsonValue.FromBool(true));
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "History entry deleted.", data);
        }

        // ------------------------------------------------------------------------------------------
        // Redaction Handler

        private CommandEnvelope HandleRedactApply(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "redact.apply", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string docId = GetOptionalString(parameters, "documentId");
            string rawPath = GetOptionalString(parameters, "path");
            if (string.IsNullOrEmpty(rawPath)) rawPath = GetOptionalString(parameters, "sourcePath");

            EccentricDocument targetDoc = null;
            bool ownsTempDoc = false;

            try
            {
                if (!string.IsNullOrEmpty(docId))
                {
                    if (!TryLookupSessionDocument(grant, docId, out targetDoc, out code, out error))
                    {
                        return ErrorEnv(reqId, code, null, error);
                    }
                }
                else if (!string.IsNullOrEmpty(rawPath))
                {
                    string resolvedSrc;
                    string pathErr;
                    if (!PathSafety.TryValidateWithinRoot(grant.WorkspaceRoot, rawPath, out resolvedSrc, out pathErr))
                    {
                        return ErrorEnv(reqId, ErrorCodes.PATH_OUT_OF_SCOPE, ErrorCodes.PATH_OUT_OF_SCOPE, "Redaction source outside workspace: " + pathErr);
                    }

                    Bitmap srcBmp;
                    ImageHeaderInfo hdr;
                    if (!ImageFileCodec.TryLoadBitmapBounded(resolvedSrc, out srcBmp, out hdr, out code, out error))
                    {
                        return ErrorEnv(reqId, code, null, error);
                    }
                    try
                    {
                        targetDoc = new EccentricDocument(srcBmp, null, null, true, grant.SessionId);
                        ownsTempDoc = true;
                    }
                    finally
                    {
                        srcBmp.Dispose();
                    }
                }
                else
                {
                    return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "redact.apply requires 'documentId' or workspace 'path'.");
                }

                JsonValue opsToApply = BuildRedactionOperations(parameters, out error);
                if (error != null)
                {
                    return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, error);
                }

                if (opsToApply != null && opsToApply.ArrayValue.Count > 0)
                {
                    List<string> affected;
                    bool replayed;
                    string batchReqId = string.IsNullOrEmpty(reqId) ? ("redact_" + Guid.NewGuid().ToString("N")) : ("redact_" + reqId);
                    if (!targetDoc.ApplyAgentBatch(targetDoc.Revision, batchReqId, opsToApply, out affected, out replayed, out code, out error))
                    {
                        return ErrorEnv(reqId, code, null, error);
                    }
                }

                List<AnnotationObject> currentObjects = targetDoc.Objects;
                bool hasAnyRedact = false;
                for (int i = 0; i < currentObjects.Count; i++)
                {
                    if (currentObjects[i] != null && currentObjects[i].Kind == AnnotationKind.Redact)
                    {
                        hasAnyRedact = true;
                        break;
                    }
                }
                if (!hasAnyRedact)
                {
                    return ErrorEnv(reqId, ErrorCodes.INVALID_ARGUMENT, null, "redact.apply requires at least one opaque redaction region.");
                }

                targetDoc.SourceSensitive = true;

                string outputPath = GetOptionalString(parameters, "outputPath");
                string format = GetOptionalString(parameters, "format");
                int jpegQuality = GetOptionalInt(parameters, "jpegQuality") ?? 92;
                bool allowOverwrite = GetOptionalBool(parameters, "allowOverwrite", false);
                bool recordHistory = GetOptionalBool(parameters, "recordHistory", true);

                ArtifactReceipt receipt;
                List<string> warnings;
                byte[] redactedPngBytesForHistory = null;
                int outWidth = 0;
                int outHeight = 0;

                using (EccentricRenderResult rr = targetDoc.RenderFinal())
                {
                    if (!rr.ContainsRedactions || !rr.RedactionVerified)
                    {
                        return ErrorEnv(reqId, ErrorCodes.INTERNAL_ERROR, null, "Opaque redaction pixel verification failed.");
                    }
                    outWidth = rr.Image.Width;
                    outHeight = rr.Image.Height;
                    redactedPngBytesForHistory = EccentricCaptureHandoff.EncodeCleanPngBytes(rr.Image);

                    if (!string.IsNullOrEmpty(outputPath))
                    {
                        string resolvedOut;
                        string pathErr;
                        if (!PathSafety.TryValidateWithinRoot(grant.WorkspaceRoot, outputPath, out resolvedOut, out pathErr))
                        {
                            return ErrorEnv(reqId, ErrorCodes.PATH_OUT_OF_SCOPE, ErrorCodes.PATH_OUT_OF_SCOPE, "Redaction output path outside workspace: " + pathErr);
                        }

                        if (!targetDoc.ExportFlattened(
                            resolvedOut,
                            format,
                            jpegQuality,
                            allowOverwrite,
                            true,
                            true,
                            out receipt,
                            out warnings,
                            out code,
                            out error))
                        {
                            return ErrorEnv(reqId, code, null, error);
                        }
                    }
                    else
                    {
                        warnings = new List<string>(rr.Warnings);
                        if (!CreateLeasedReceiptFromPngBytes(
                            redactedPngBytesForHistory,
                            outWidth,
                            outHeight,
                            targetDoc.Revision,
                            rr.Transform,
                            true,
                            out receipt,
                            out code,
                            out error))
                        {
                            return ErrorEnv(reqId, code, null, error);
                        }
                    }
                }

                string historyEntryId = null;
                if (recordHistory && _historyStore.Mode != HistoryRetentionMode.Off)
                {
                    HistoryEntry histEntry;
                    string hCode, hErr;
                    if (_historyStore.AddCapture(
                        redactedPngBytesForHistory,
                        outWidth,
                        outHeight,
                        true,
                        "Redacted Derivative",
                        null,
                        out histEntry,
                        out hCode,
                        out hErr) && histEntry != null)
                    {
                        historyEntryId = histEntry.EntryId;
                    }
                }

                if (!ownsTempDoc)
                {
                    RefreshFollowingPinsForDocument(grant.SessionId, targetDoc);
                }

                JsonValue data = JsonValue.Object();
                data.Set("documentId", JsonValue.FromString(targetDoc.DocumentId));
                data.Set("revision", JsonValue.FromInt(targetDoc.Revision));
                data.Set("redacted", JsonValue.FromBool(true));
                data.Set("redactionVerified", JsonValue.FromBool(true));
                data.Set("metadataStripped", JsonValue.FromBool(true));
                data.Set("historyEntryId", historyEntryId != null ? JsonValue.FromString(historyEntryId) : JsonValue.Null());
                data.Set("artifact", receipt.ToJson());

                List<ArtifactReceipt> arts = new List<ArtifactReceipt>();
                arts.Add(receipt);
                return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Opaque redaction applied and verified.", data, arts, warnings);
            }
            finally
            {
                if (ownsTempDoc && targetDoc != null)
                {
                    targetDoc.Dispose();
                }
            }
        }

        // ------------------------------------------------------------------------------------------
        // Job Handlers

        private CommandEnvelope HandleJobStatus(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "job.status", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string jobId = GetOptionalString(parameters, "jobId");
            JobRecord job;
            if (!_sessionManager.GetJob(jobId, grant.SessionId, out job, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Job status retrieved.", job.ToJson());
        }

        private CommandEnvelope HandleJobWait(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "job.wait", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string jobId = GetOptionalString(parameters, "jobId");
            int timeoutMs = GetOptionalInt(parameters, "timeoutMs") ?? 5000;
            if (timeoutMs < 1) timeoutMs = 1;
            if (timeoutMs > 30000) timeoutMs = 30000;

            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            JobRecord job = null;

            while (true)
            {
                if (!_sessionManager.GetJob(jobId, grant.SessionId, out job, out code, out error))
                {
                    return ErrorEnv(reqId, code, null, error);
                }
                if (job.IsTerminal || DateTime.UtcNow >= deadline || _disposed != 0)
                {
                    break;
                }
                Thread.Sleep(25);
            }

            JsonValue data = job.ToJson();
            data.Set("timedOut", JsonValue.FromBool(!job.IsTerminal));
            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, job.IsTerminal ? "Job reached terminal state." : "Job wait elapsed.", data);
        }

        private CommandEnvelope HandleJobCancel(string reqId, string sessionId, JsonValue parameters)
        {
            SessionGrant grant;
            string code, error;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, "job.cancel", DateTime.UtcNow, out grant, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            string jobId = GetOptionalString(parameters, "jobId");
            JobRecord job;
            if (!_sessionManager.CancelJob(jobId, grant.SessionId, out job, out code, out error))
            {
                return ErrorEnv(reqId, code, null, error);
            }

            return CommandEnvelope.Success(reqId, EditionProfile.Eccentric, "Job cancelled.", job.ToJson());
        }

        // ------------------------------------------------------------------------------------------
        // Helpers

        private bool TryResolveSessionDocument(
            string sessionId,
            string requiredAction,
            JsonValue parameters,
            out SessionGrant grant,
            out EccentricDocument doc,
            out string code,
            out string error)
        {
            doc = null;
            if (!_sessionManager.TryValidateActiveGrant(sessionId, requiredAction, DateTime.UtcNow, out grant, out code, out error))
            {
                return false;
            }

            string docId = GetOptionalString(parameters, "documentId");
            return TryLookupSessionDocument(grant, docId, out doc, out code, out error);
        }

        private bool TryLookupSessionDocument(
            SessionGrant grant,
            string docId,
            out EccentricDocument doc,
            out string code,
            out string error)
        {
            doc = null;
            if (string.IsNullOrEmpty(docId))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Missing required string 'documentId'.";
                return false;
            }

            bool owned;
            lock (_sessionManager)
            {
                owned = grant.OwnedDocumentIds != null && grant.OwnedDocumentIds.Contains(docId);
            }

            lock (_sync)
            {
                if (!_documents.TryGetValue(docId, out doc))
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Document '" + docId + "' does not exist or has been closed.";
                    return false;
                }
            }

            if (!owned || !string.Equals(doc.SessionId, grant.SessionId, StringComparison.Ordinal))
            {
                doc = null;
                code = ErrorCodes.NOT_OWNER;
                error = "Document '" + docId + "' does not belong to session '" + grant.SessionId + "'.";
                return false;
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private void DisposeDocumentsForSession(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId)) return;
            List<EccentricDocument> toDispose = new List<EccentricDocument>();
            lock (_sync)
            {
                List<string> keysToRemove = new List<string>();
                foreach (KeyValuePair<string, EccentricDocument> kv in _documents)
                {
                    if (string.Equals(kv.Value.SessionId, sessionId, StringComparison.Ordinal))
                    {
                        keysToRemove.Add(kv.Key);
                        toDispose.Add(kv.Value);
                    }
                }
                for (int i = 0; i < keysToRemove.Count; i++)
                {
                    _documents.Remove(keysToRemove[i]);
                }
            }
            for (int i = 0; i < toDispose.Count; i++)
            {
                try { toDispose[i].Dispose(); }
                catch (Exception) { }
            }
        }

        private void RefreshFollowingPinsForDocument(string sessionId, EccentricDocument doc)
        {
            if (doc == null) return;
            List<PinRecord> pins = _pinStore.ListPins(PinOwnerKind.AgentSession, sessionId);
            List<PinRecord> followers = new List<PinRecord>();
            for (int i = 0; i < pins.Count; i++)
            {
                if (pins[i].FollowMode == PinFollowMode.FollowSession
                    && string.Equals(pins[i].DocumentId, doc.DocumentId, StringComparison.Ordinal))
                {
                    followers.Add(pins[i]);
                }
            }
            if (followers.Count == 0) return;

            using (EccentricRenderResult rr = doc.RenderFinal())
            {
                ArtifactReceipt receipt;
                string code, err;
                if (!CreateLeasedReceiptFromBitmap(rr.Image, doc.Revision, rr.Transform, doc.SourceSensitive, out receipt, out code, out err))
                {
                    return;
                }
                for (int i = 0; i < followers.Count; i++)
                {
                    PinRecord updated;
                    _pinStore.TryUpdatePin(
                        followers[i].PinId,
                        PinOwnerKind.AgentSession,
                        sessionId,
                        null,
                        null,
                        null,
                        null,
                        null,
                        doc.Revision,
                        receipt.Path,
                        out updated,
                        out code,
                        out err);
                }
            }
            SyncPinUi();
        }

        private bool CreateLeasedReceiptFromBitmap(
            Bitmap bmp,
            int docRevision,
            SourceToOutputTransform transform,
            bool redacted,
            out ArtifactReceipt receipt,
            out string code,
            out string error)
        {
            byte[] pngBytes = EccentricCaptureHandoff.EncodeCleanPngBytes(bmp);
            return CreateLeasedReceiptFromPngBytes(pngBytes, bmp.Width, bmp.Height, docRevision, transform, redacted, out receipt, out code, out error);
        }

        private bool CreateLeasedReceiptFromPngBytes(
            byte[] pngBytes,
            int widthPx,
            int heightPx,
            int docRevision,
            SourceToOutputTransform transform,
            bool redacted,
            out ArtifactReceipt receipt,
            out string code,
            out string error)
        {
            receipt = null;
            int swept;
            _leaseStore.SweepExpired(out swept);
            LeaseEntry entry;
            if (!_leaseStore.CreateLeasedArtifact(
                pngBytes,
                ".png",
                "image",
                "image/png",
                widthPx,
                heightPx,
                EditionProfile.Eccentric.Id,
                ResourceBudgets.DefaultLeaseMinutes,
                redacted,
                out entry,
                out code,
                out error))
            {
                return false;
            }
            receipt = entry.ToReceipt();
            receipt.DocumentRevision = docRevision;
            receipt.Transform = transform ?? SourceToOutputTransform.Identity(widthPx, heightPx);
            receipt.Redacted = redacted;
            if (redacted)
            {
                receipt.DisclosureMode = "redacted_derivative";
            }
            return true;
        }

        private bool ValidatePathInWorkspaceOrLease(string workspaceRoot, string rawPath, out string resolvedPath, out string error)
        {
            if (PathSafety.TryValidateWithinRoot(workspaceRoot, rawPath, out resolvedPath, out error))
            {
                return true;
            }
            string leaseErr;
            if (!string.IsNullOrEmpty(_leaseStore.CacheRoot)
                && PathSafety.TryValidateWithinRoot(_leaseStore.CacheRoot, rawPath, out resolvedPath, out leaseErr))
            {
                error = null;
                return true;
            }
            error = "Path is outside allowed session workspace and app lease cache: " + error;
            return false;
        }

        private static JsonValue BuildRedactionOperations(JsonValue parameters, out string error)
        {
            error = null;
            JsonValue opsVal = parameters.Get("operations");
            if (opsVal != null && opsVal.Kind != JsonKind.Null)
            {
                if (opsVal.Kind != JsonKind.Array)
                {
                    error = "redact.apply 'operations' must be an array.";
                    return null;
                }
                for (int i = 0; i < opsVal.ArrayValue.Count; i++)
                {
                    JsonValue item = opsVal.ArrayValue[i];
                    JsonValue obj = item != null ? item.Get("object") : null;
                    string kind = obj != null ? GetOptionalString(obj, "kind") : null;
                    if (!string.Equals(kind, "redact", StringComparison.Ordinal))
                    {
                        error = "redact.apply 'operations' may only add 'redact' objects.";
                        return null;
                    }
                }
                return opsVal;
            }

            JsonValue regionsVal = parameters.Get("regions");
            if (regionsVal == null) regionsVal = parameters.Get("rectangles");
            if (regionsVal == null) regionsVal = parameters.Get("rects");
            if (regionsVal == null) regionsVal = parameters.Get("redactions");
            if (regionsVal == null || regionsVal.Kind == JsonKind.Null)
            {
                return null;
            }
            if (regionsVal.Kind != JsonKind.Array)
            {
                error = "redact.apply 'regions' must be a JSON array.";
                return null;
            }

            JsonValue ops = JsonValue.Array();
            for (int i = 0; i < regionsVal.ArrayValue.Count; i++)
            {
                JsonValue r = regionsVal.ArrayValue[i];
                if (r == null || r.Kind != JsonKind.Object)
                {
                    error = "Each redaction region must be an object {x, y, width, height}.";
                    return null;
                }
                int? x = GetOptionalInt(r, "x");
                int? y = GetOptionalInt(r, "y");
                int? w = GetOptionalInt(r, "width");
                int? h = GetOptionalInt(r, "height");
                if (!x.HasValue || !y.HasValue || !w.HasValue || !h.HasValue)
                {
                    error = "Each redaction region requires integer x, y, width, height.";
                    return null;
                }
                string colorHex = GetOptionalString(r, "color");
                if (string.IsNullOrEmpty(colorHex)) colorHex = "#000000";

                JsonValue geom = JsonValue.Object();
                geom.Set("x", JsonValue.FromInt(x.Value));
                geom.Set("y", JsonValue.FromInt(y.Value));
                geom.Set("width", JsonValue.FromInt(w.Value));
                geom.Set("height", JsonValue.FromInt(h.Value));

                JsonValue style = JsonValue.Object();
                style.Set("color", JsonValue.FromString(colorHex));

                JsonValue obj = JsonValue.Object();
                obj.Set("kind", JsonValue.FromString("redact"));
                obj.Set("geometry", geom);
                obj.Set("style", style);

                JsonValue addOp = JsonValue.Object();
                addOp.Set("op", JsonValue.FromString("add"));
                addOp.Set("object", obj);
                ops.Add(addOp);
            }
            return ops;
        }

        private static bool TryParseOptionalBounds(JsonValue parameters, int defaultW, int defaultH, out IntRect bounds, out string error)
        {
            error = null;
            JsonValue bVal = parameters.Get("bounds");
            if (bVal != null && bVal.Kind != JsonKind.Null)
            {
                return TryParseBoundsObject(bVal, out bounds, out error);
            }

            int? x = GetOptionalInt(parameters, "x");
            int? y = GetOptionalInt(parameters, "y");
            int? w = GetOptionalInt(parameters, "width");
            int? h = GetOptionalInt(parameters, "height");

            int fx = x ?? 80;
            int fy = y ?? 80;
            int fw = w ?? defaultW;
            int fh = h ?? defaultH;
            if (fw <= 0 || fh <= 0)
            {
                bounds = IntRect.Empty;
                error = "Pin bounds width and height must be positive.";
                return false;
            }
            bounds = new IntRect(fx, fy, fw, fh);
            return true;
        }

        private static bool TryParseBoundsObject(JsonValue bVal, out IntRect bounds, out string error)
        {
            bounds = IntRect.Empty;
            if (bVal == null || bVal.Kind != JsonKind.Object)
            {
                error = "'bounds' must be an object {x, y, width, height}.";
                return false;
            }
            int? x = GetOptionalInt(bVal, "x");
            int? y = GetOptionalInt(bVal, "y");
            int? w = GetOptionalInt(bVal, "width");
            int? h = GetOptionalInt(bVal, "height");
            if (!x.HasValue || !y.HasValue || !w.HasValue || !h.HasValue || w.Value <= 0 || h.Value <= 0)
            {
                error = "'bounds' requires integer x, y and positive width, height.";
                return false;
            }
            bounds = new IntRect(x.Value, y.Value, w.Value, h.Value);
            error = null;
            return true;
        }

        private void SyncPinUi()
        {
            if (_pinManager != null)
            {
                _pinManager.SyncFromStore();
            }
        }

        private void UpdateBannerOnUiThread(string sessionId, string callerLabel, bool show)
        {
            SessionBannerForm banner = _bannerForm;
            if (banner == null) return;
            RunOnUiThread(delegate
            {
                if (banner.IsDisposed) return;
                if (show && !string.IsNullOrEmpty(sessionId))
                {
                    banner.ShowForSession(sessionId, callerLabel);
                }
                else
                {
                    banner.ClearSession();
                }
            });
        }

        private void RefreshBannerOnUiThread()
        {
            SessionBannerForm banner = _bannerForm;
            if (banner == null) return;
            RunOnUiThread(delegate
            {
                if (!banner.IsDisposed && banner.Visible)
                {
                    banner.RefreshLiveStatus();
                }
            });
        }

        private void NotifySessionStateChanged(string sessionId)
        {
            Action<string> cb = SessionStateChanged;
            if (cb != null)
            {
                try { cb(sessionId); }
                catch (Exception) { }
            }
        }

        private void RunOnUiThread(MethodInvoker action)
        {
            if (action == null) return;
            if (_uiMarshaler != null && _uiMarshaler.InvokeRequired)
            {
                _uiMarshaler.Invoke(action);
            }
            else
            {
                action();
            }
        }

        private void HookSystemEvents()
        {
            if (_systemEventsHooked) return;
            try
            {
                SystemEvents.SessionSwitch += OnSystemSessionSwitch;
                _systemEventsHooked = true;
            }
            catch (Exception)
            {
            }
        }

        private void UnhookSystemEvents()
        {
            if (!_systemEventsHooked) return;
            try
            {
                SystemEvents.SessionSwitch -= OnSystemSessionSwitch;
            }
            catch (Exception)
            {
            }
            _systemEventsHooked = false;
        }

        private void OnSystemSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            HandleSystemSessionSwitch(e.Reason);
        }

        private CommandEnvelope ErrorEnv(string reqId, string code, string subcode, string message)
        {
            return CommandEnvelope.Error(reqId, EditionProfile.Eccentric, code, subcode, message);
        }

        private JsonValue ErrorResp(string reqId, string code, string subcode, string message)
        {
            return LocalPipeIpc.BuildErrorResponse(reqId, code, subcode, message, _executablePath, _profileRoot);
        }

        private static string GetOptionalString(JsonValue obj, string key)
        {
            if (obj == null || obj.Kind != JsonKind.Object) return null;
            JsonValue v = obj.Get(key);
            if (v != null && v.Kind == JsonKind.String) return v.StringValue;
            return null;
        }

        private static int? GetOptionalInt(JsonValue obj, string key)
        {
            if (obj == null || obj.Kind != JsonKind.Object) return null;
            JsonValue v = obj.Get(key);
            if (v == null || v.Kind == JsonKind.Null) return null;
            long val;
            if (v.AsInt(out val) && val >= int.MinValue && val <= int.MaxValue)
            {
                return (int)val;
            }
            return null;
        }

        private static double? GetOptionalDouble(JsonValue obj, string key)
        {
            if (obj == null || obj.Kind != JsonKind.Object) return null;
            JsonValue v = obj.Get(key);
            if (v == null || v.Kind == JsonKind.Null) return null;
            double val;
            if (v.AsDouble(out val)) return val;
            return null;
        }

        private static bool GetOptionalBool(JsonValue obj, string key, bool defaultVal)
        {
            bool? b = GetOptionalNullableBool(obj, key);
            return b.HasValue ? b.Value : defaultVal;
        }

        private static bool? GetOptionalNullableBool(JsonValue obj, string key)
        {
            if (obj == null || obj.Kind != JsonKind.Object) return null;
            JsonValue v = obj.Get(key);
            if (v == null || v.Kind != JsonKind.Bool) return null;
            return v.BoolValue;
        }

        private static string[] GetStringArray(JsonValue obj, string key)
        {
            if (obj == null || obj.Kind != JsonKind.Object) return null;
            JsonValue v = obj.Get(key);
            if (v == null || v.Kind != JsonKind.Array) return null;
            List<string> list = new List<string>(v.ArrayValue.Count);
            for (int i = 0; i < v.ArrayValue.Count; i++)
            {
                JsonValue item = v.ArrayValue[i];
                if (item != null && item.Kind == JsonKind.String)
                {
                    list.Add(item.StringValue);
                }
            }
            return list.ToArray();
        }
    }
}
