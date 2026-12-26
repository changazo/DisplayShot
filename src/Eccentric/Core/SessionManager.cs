using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public enum SessionState
    {
        AwaitingUser = 0,
        Active = 1,
        Paused = 2,
        Revoked = 3,
        Expired = 4,
        Closed = 5
    }

    public enum JobState
    {
        Queued = 0,
        AwaitingUser = 1,
        Running = 2,
        Finalizing = 3,
        Completed = 4,
        Failed = 5,
        Cancelled = 6,
        Partial = 7
    }

    public sealed class SessionGrant
    {
        public string SessionId { get; set; }
        public string Edition { get; set; }
        public int InstancePid { get; set; }
        public string ExecutablePath { get; set; }
        public string ProfileRoot { get; set; }
        public string CallerLabel { get; set; }
        public string WorkspaceRoot { get; set; }
        public HashSet<string> AllowedActions { get; set; }
        public bool AllowScopedRefresh { get; set; }
        public string ScopedSourceDescription { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
        public DateTime ConsentDeadlineUtc { get; set; }
        public int MaxRefreshes { get; set; }
        public int RemainingRefreshes { get; set; }
        public int MaxPins { get; set; }
        public SessionState State { get; set; }
        public string StateReason { get; set; }
        public HashSet<string> OwnedDocumentIds { get; set; }

        public SessionGrant()
        {
            Edition = EditionProfile.Eccentric.Id;
            ExecutablePath = "";
            ProfileRoot = "";
            CallerLabel = "";
            WorkspaceRoot = "";
            AllowedActions = new HashSet<string>(StringComparer.Ordinal);
            AllowScopedRefresh = false;
            ScopedSourceDescription = "";
            MaxRefreshes = SessionManager.DefaultMaxRefreshes;
            RemainingRefreshes = 0;
            MaxPins = SessionManager.DefaultMaxPins;
            State = SessionState.AwaitingUser;
            StateReason = "";
            OwnedDocumentIds = new HashSet<string>(StringComparer.Ordinal);
        }

        public bool IsActiveAt(DateTime utcNow)
        {
            DateTime now = SessionManager.NormalizeUtc(utcNow);
            return State == SessionState.Active && now < ExpiresAtUtc;
        }

        public JsonValue ToStatusJson(DateTime utcNow)
        {
            DateTime now = SessionManager.NormalizeUtc(utcNow);
            bool active = IsActiveAt(now);
            SessionState effectiveState = State;
            if (State == SessionState.Active && now >= ExpiresAtUtc)
            {
                effectiveState = SessionState.Expired;
            }

            long remainingSeconds = 0;
            if (active)
            {
                TimeSpan rem = ExpiresAtUtc - now;
                remainingSeconds = (long)Math.Floor(rem.TotalSeconds);
                if (remainingSeconds < 0)
                {
                    remainingSeconds = 0;
                }
            }

            JsonValue obj = JsonValue.Object();
            obj.Set("sessionId", JsonValue.FromString(SessionId ?? ""));
            obj.Set("edition", JsonValue.FromString(Edition ?? EditionProfile.Eccentric.Id));
            obj.Set("instancePid", JsonValue.FromInt(InstancePid));
            obj.Set("executablePath", JsonValue.FromString(ExecutablePath ?? ""));
            obj.Set("profileRoot", JsonValue.FromString(ProfileRoot ?? ""));
            obj.Set("callerLabel", JsonValue.FromString(CallerLabel ?? ""));
            obj.Set("callerLabelTrusted", JsonValue.FromBool(false));
            obj.Set("workspaceRoot", JsonValue.FromString(WorkspaceRoot ?? ""));

            JsonValue actionsArr = JsonValue.Array();
            if (AllowedActions != null)
            {
                List<string> sortedActions = new List<string>(AllowedActions);
                sortedActions.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedActions.Count; i++)
                {
                    actionsArr.Add(JsonValue.FromString(sortedActions[i]));
                }
            }
            obj.Set("allowedActions", actionsArr);

            obj.Set("allowScopedRefresh", JsonValue.FromBool(AllowScopedRefresh));
            obj.Set("scopedSourceDescription", JsonValue.FromString(ScopedSourceDescription ?? ""));
            obj.Set("createdAtUtc", JsonValue.FromString(SessionManager.FormatUtc(CreatedAtUtc)));
            obj.Set("expiresAtUtc", JsonValue.FromString(SessionManager.FormatUtc(ExpiresAtUtc)));
            obj.Set("consentDeadlineUtc", JsonValue.FromString(SessionManager.FormatUtc(ConsentDeadlineUtc)));
            obj.Set("maxRefreshes", JsonValue.FromInt(MaxRefreshes));
            obj.Set("remainingRefreshes", JsonValue.FromInt(RemainingRefreshes));
            obj.Set("maxPins", JsonValue.FromInt(MaxPins));
            obj.Set("state", JsonValue.FromString(SessionManager.SessionStateToWireString(effectiveState)));
            obj.Set("stateReason", JsonValue.FromString(StateReason ?? ""));
            obj.Set("isActive", JsonValue.FromBool(active));
            obj.Set("remainingSeconds", JsonValue.FromInt(remainingSeconds));

            JsonValue docIdsArr = JsonValue.Array();
            if (OwnedDocumentIds != null)
            {
                List<string> sortedDocs = new List<string>(OwnedDocumentIds);
                sortedDocs.Sort(StringComparer.Ordinal);
                for (int i = 0; i < sortedDocs.Count; i++)
                {
                    docIdsArr.Add(JsonValue.FromString(sortedDocs[i]));
                }
            }
            obj.Set("ownedDocumentIds", docIdsArr);

            return obj;
        }
    }

    public sealed class JobRecord
    {
        public string JobId { get; set; }
        public string SessionId { get; set; }
        public string Command { get; set; }
        public string RequestId { get; set; }
        public JobState State { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
        public DateTime DeadlineUtc { get; set; }
        public string ProgressMessage { get; set; }
        public string ResultCode { get; set; }
        public string ResultSubcode { get; set; }
        public string ResultMessage { get; set; }
        public JsonValue ResultData { get; set; }
        public List<ArtifactReceipt> Artifacts { get; set; }
        public bool Committed { get; set; }

        public JobRecord()
        {
            JobId = "";
            SessionId = "";
            Command = "";
            RequestId = "";
            State = JobState.Queued;
            ProgressMessage = "";
            Artifacts = new List<ArtifactReceipt>();
            Committed = false;
        }

        public bool IsTerminal
        {
            get
            {
                return State == JobState.Completed
                    || State == JobState.Failed
                    || State == JobState.Cancelled
                    || State == JobState.Partial;
            }
        }

        public JsonValue ToJson()
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("jobId", JsonValue.FromString(JobId ?? ""));
            obj.Set("sessionId", JsonValue.FromString(SessionId ?? ""));
            obj.Set("command", JsonValue.FromString(Command ?? ""));
            obj.Set("requestId", JsonValue.FromString(RequestId ?? ""));
            obj.Set("state", JsonValue.FromString(SessionManager.JobStateToWireString(State)));
            obj.Set("isTerminal", JsonValue.FromBool(IsTerminal));
            obj.Set("createdAtUtc", JsonValue.FromString(SessionManager.FormatUtc(CreatedAtUtc)));
            obj.Set("updatedAtUtc", JsonValue.FromString(SessionManager.FormatUtc(UpdatedAtUtc)));
            obj.Set("deadlineUtc", JsonValue.FromString(SessionManager.FormatUtc(DeadlineUtc)));
            obj.Set("progressMessage", JsonValue.FromString(ProgressMessage ?? ""));
            obj.Set("resultCode", ResultCode != null ? JsonValue.FromString(ResultCode) : JsonValue.Null());
            obj.Set("resultSubcode", ResultSubcode != null ? JsonValue.FromString(ResultSubcode) : JsonValue.Null());
            obj.Set("resultMessage", ResultMessage != null ? JsonValue.FromString(ResultMessage) : JsonValue.Null());
            obj.Set("resultData", ResultData != null ? ResultData : JsonValue.Null());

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
            obj.Set("committed", JsonValue.FromBool(Committed));
            return obj;
        }
    }

    public sealed class SessionManager
    {
        public const int DefaultSessionMinutes = 15;
        public const int MaxSessionMinutes = 60;
        public const int DefaultConsentSeconds = 60;
        public const int DefaultMaxRefreshes = 12;
        public const int DefaultMaxPins = 8;
        public const int DefaultMaxConcurrentJobs = 4;
        public const int IdempotencyCacheCapacity = 128;
        private const int MaxTrackedSessions = 64;
        private const int MaxTrackedTerminalJobs = 256;

        private sealed class IdempotencyEntry
        {
            public string Key;
            public string PayloadHash;
            public JsonValue Response;
            public DateTime RecordedAtUtc;
        }

        private readonly object _sync = new object();
        private readonly Dictionary<string, SessionGrant> _sessions = new Dictionary<string, SessionGrant>(StringComparer.Ordinal);
        private readonly Dictionary<string, JobRecord> _jobs = new Dictionary<string, JobRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string, IdempotencyEntry> _idempotencyCache = new Dictionary<string, IdempotencyEntry>(StringComparer.Ordinal);
        private readonly Queue<string> _idempotencyOrder = new Queue<string>();
        private readonly int _instancePid;
        private int _maxConcurrentJobs;

        public SessionManager()
            : this(DefaultMaxConcurrentJobs)
        {
        }

        public SessionManager(int maxConcurrentJobs)
        {
            _maxConcurrentJobs = maxConcurrentJobs > 0 ? maxConcurrentJobs : DefaultMaxConcurrentJobs;
            try
            {
                _instancePid = System.Diagnostics.Process.GetCurrentProcess().Id;
            }
            catch (Exception)
            {
                _instancePid = 0;
            }
        }

        public int MaxConcurrentJobs
        {
            get
            {
                lock (_sync)
                {
                    return _maxConcurrentJobs;
                }
            }
            set
            {
                lock (_sync)
                {
                    _maxConcurrentJobs = value > 0 ? value : 1;
                }
            }
        }

        public bool RequestSession(
            string callerLabel,
            string workspaceRoot,
            string[] requestedActions,
            bool allowScopedRefresh,
            int? requestedMinutes,
            int? requestedMaxRefreshes,
            int? requestedMaxPins,
            string executablePath,
            string profileRoot,
            out SessionGrant grant,
            out string code,
            out string error)
        {
            grant = null;

            if (string.IsNullOrEmpty(workspaceRoot) || workspaceRoot.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Workspace root is required when requesting a live session.";
                return false;
            }

            string resolvedWorkspace;
            string pathErr;
            if (!PathSafety.TryResolveLocalPath(workspaceRoot, out resolvedWorkspace, out pathErr))
            {
                code = ErrorCodes.PATH_OUT_OF_SCOPE;
                error = pathErr;
                return false;
            }

            string resolvedExe = "";
            if (!string.IsNullOrEmpty(executablePath) && executablePath.Trim().Length > 0)
            {
                if (!PathSafety.TryResolveLocalPath(executablePath, out resolvedExe, out pathErr))
                {
                    code = ErrorCodes.PATH_OUT_OF_SCOPE;
                    error = "Invalid executablePath: " + pathErr;
                    return false;
                }
            }

            string resolvedProfile = "";
            if (!string.IsNullOrEmpty(profileRoot) && profileRoot.Trim().Length > 0)
            {
                if (!PathSafety.TryResolveLocalPath(profileRoot, out resolvedProfile, out pathErr))
                {
                    code = ErrorCodes.PATH_OUT_OF_SCOPE;
                    error = "Invalid profileRoot: " + pathErr;
                    return false;
                }
            }

            int durationMinutes = DefaultSessionMinutes;
            if (requestedMinutes.HasValue)
            {
                if (requestedMinutes.Value <= 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Requested session duration must be at least 1 minute.";
                    return false;
                }
                durationMinutes = requestedMinutes.Value > MaxSessionMinutes
                    ? MaxSessionMinutes
                    : requestedMinutes.Value;
            }

            int maxRefreshes = DefaultMaxRefreshes;
            if (requestedMaxRefreshes.HasValue)
            {
                if (requestedMaxRefreshes.Value < 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Requested maxRefreshes cannot be negative.";
                    return false;
                }
                maxRefreshes = requestedMaxRefreshes.Value;
            }

            int maxPins = DefaultMaxPins;
            if (requestedMaxPins.HasValue)
            {
                if (requestedMaxPins.Value < 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Requested maxPins cannot be negative.";
                    return false;
                }
                maxPins = requestedMaxPins.Value;
            }

            HashSet<string> actions = new HashSet<string>(StringComparer.Ordinal);
            if (requestedActions != null)
            {
                for (int i = 0; i < requestedActions.Length; i++)
                {
                    string act = requestedActions[i];
                    if (string.IsNullOrEmpty(act))
                    {
                        continue;
                    }
                    string trimmed = act.Trim();
                    if (trimmed.Length > 0)
                    {
                        actions.Add(trimmed);
                    }
                }
            }
            if (actions.Count == 0)
            {
                string[] defaults = new[]
                {
                    "document.import", "document.info", "document.apply", "document.undo", "document.redo",
                    "document.render", "document.close", "image.export",
                    "pin.create", "pin.list", "pin.update", "pin.show", "pin.hide", "pin.close",
                    "redact.apply", "job.status", "job.wait", "job.cancel"
                };
                for (int i = 0; i < defaults.Length; i++) actions.Add(defaults[i]);
            }

            string sanitizedCaller = SanitizeUntrustedCallerLabel(callerLabel);

            lock (_sync)
            {
                DateTime now = DateTime.UtcNow;
                PruneClosedOrExpiredSessionsLocked(now);

                int nonTerminalSessionCount = 0;
                foreach (KeyValuePair<string, SessionGrant> kv in _sessions)
                {
                    SessionGrant existing = kv.Value;
                    if (existing.State == SessionState.AwaitingUser
                        || existing.State == SessionState.Active
                        || existing.State == SessionState.Paused)
                    {
                        nonTerminalSessionCount++;
                    }
                }
                if (nonTerminalSessionCount >= MaxTrackedSessions)
                {
                    code = ErrorCodes.BUSY;
                    error = "Maximum number of tracked live sessions reached.";
                    return false;
                }

                string sessionId = "sess_" + GenerateRandomHex(12);
                while (_sessions.ContainsKey(sessionId))
                {
                    sessionId = "sess_" + GenerateRandomHex(12);
                }

                SessionGrant created = new SessionGrant();
                created.SessionId = sessionId;
                created.Edition = EditionProfile.Eccentric.Id;
                created.InstancePid = _instancePid;
                created.ExecutablePath = resolvedExe;
                created.ProfileRoot = resolvedProfile;
                created.CallerLabel = sanitizedCaller;
                created.WorkspaceRoot = resolvedWorkspace;
                created.AllowedActions = actions;
                created.AllowScopedRefresh = allowScopedRefresh;
                created.ScopedSourceDescription = "";
                created.CreatedAtUtc = now;
                created.ExpiresAtUtc = now.AddMinutes(durationMinutes);
                created.ConsentDeadlineUtc = now.AddSeconds(DefaultConsentSeconds);
                created.MaxRefreshes = maxRefreshes;
                created.RemainingRefreshes = allowScopedRefresh ? maxRefreshes : 0;
                created.MaxPins = maxPins;
                created.State = SessionState.AwaitingUser;
                created.StateReason = "Awaiting explicit user consent.";

                _sessions[sessionId] = created;
                grant = created;
                code = ErrorCodes.PENDING;
                error = null;
                return true;
            }
        }

        public bool ApproveSession(
            string sessionId,
            string[] approvedActions,
            bool allowScopedRefresh,
            int durationMinutes,
            int maxRefreshes,
            int maxPins,
            string scopedSourceDescription,
            out string code,
            out string error)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "sessionId cannot be empty.";
                return false;
            }
            if (durationMinutes <= 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Session durationMinutes must be at least 1.";
                return false;
            }
            if (maxRefreshes < 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "maxRefreshes cannot be negative.";
                return false;
            }
            if (maxPins < 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "maxPins cannot be negative.";
                return false;
            }

            int effectiveDuration = durationMinutes > MaxSessionMinutes ? MaxSessionMinutes : durationMinutes;

            lock (_sync)
            {
                SessionGrant grant;
                if (!_sessions.TryGetValue(sessionId, out grant))
                {
                    code = ErrorCodes.SESSION_EXPIRED;
                    error = "Session '" + sessionId + "' was not found.";
                    return false;
                }

                if (grant.State != SessionState.AwaitingUser)
                {
                    if (grant.State == SessionState.Revoked || grant.State == SessionState.Expired || grant.State == SessionState.Closed)
                    {
                        code = ErrorCodes.SESSION_EXPIRED;
                        error = "Session '" + sessionId + "' is no longer pending (state: " + SessionStateToWireString(grant.State) + ").";
                        return false;
                    }
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Session '" + sessionId + "' is not awaiting user approval (state: " + SessionStateToWireString(grant.State) + ").";
                    return false;
                }

                DateTime now = DateTime.UtcNow;
                if (now >= grant.ConsentDeadlineUtc)
                {
                    grant.State = SessionState.Expired;
                    grant.StateReason = "User consent deadline elapsed.";
                    code = ErrorCodes.TIMEOUT;
                    error = "Session consent deadline expired.";
                    return false;
                }

                HashSet<string> actions = new HashSet<string>(StringComparer.Ordinal);
                if (approvedActions != null)
                {
                    for (int i = 0; i < approvedActions.Length; i++)
                    {
                        string act = approvedActions[i];
                        if (string.IsNullOrEmpty(act))
                        {
                            continue;
                        }
                        string trimmed = act.Trim();
                        if (trimmed.Length > 0)
                        {
                            actions.Add(trimmed);
                        }
                    }
                }

                grant.AllowedActions = actions;
                grant.AllowScopedRefresh = allowScopedRefresh;
                grant.MaxRefreshes = maxRefreshes;
                grant.RemainingRefreshes = allowScopedRefresh ? maxRefreshes : 0;
                grant.MaxPins = maxPins;
                grant.ScopedSourceDescription = scopedSourceDescription != null ? scopedSourceDescription.Trim() : "";
                grant.ExpiresAtUtc = now.AddMinutes(effectiveDuration);
                grant.State = SessionState.Active;
                grant.StateReason = "Approved by user.";

                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool DenyOrCancelPendingSession(string sessionId, bool userDenied)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                return false;
            }

            lock (_sync)
            {
                SessionGrant grant;
                if (!_sessions.TryGetValue(sessionId, out grant))
                {
                    return false;
                }

                if (grant.State != SessionState.AwaitingUser)
                {
                    return false;
                }

                if (userDenied)
                {
                    grant.State = SessionState.Revoked;
                    grant.StateReason = "User denied session consent.";
                }
                else
                {
                    grant.State = SessionState.Closed;
                    grant.StateReason = "Pending session request cancelled.";
                }

                CancelNonCommittedJobsForSessionLocked(sessionId, grant.StateReason);
                return true;
            }
        }

        public bool TryValidateActiveGrant(
            string sessionId,
            string requiredAction,
            DateTime utcNow,
            out SessionGrant grant,
            out string code,
            out string error)
        {
            lock (_sync)
            {
                return TryValidateActiveGrantLocked(sessionId, requiredAction, utcNow, out grant, out code, out error);
            }
        }

        private bool TryValidateActiveGrantLocked(
            string sessionId,
            string requiredAction,
            DateTime utcNow,
            out SessionGrant grant,
            out string code,
            out string error)
        {
            grant = null;
            if (string.IsNullOrEmpty(sessionId))
            {
                code = ErrorCodes.APPROVAL_REQUIRED;
                error = "An active sessionId is required for this operation.";
                return false;
            }

            SessionGrant found;
            if (!_sessions.TryGetValue(sessionId, out found))
            {
                code = ErrorCodes.SESSION_EXPIRED;
                error = "Session '" + sessionId + "' does not exist or has expired.";
                return false;
            }

            DateTime now = NormalizeUtc(utcNow);

            if (found.State == SessionState.AwaitingUser)
            {
                code = ErrorCodes.APPROVAL_REQUIRED;
                error = "Session '" + sessionId + "' is awaiting explicit user approval.";
                return false;
            }

            if (found.State == SessionState.Paused)
            {
                code = ErrorCodes.APPROVAL_REQUIRED;
                error = "Session '" + sessionId + "' is paused and requires fresh user confirmation.";
                return false;
            }

            if (found.State == SessionState.Active && now >= found.ExpiresAtUtc)
            {
                found.State = SessionState.Expired;
                found.StateReason = "Session TTL expired.";
                CancelNonCommittedJobsForSessionLocked(sessionId, "Session TTL expired.");
                code = ErrorCodes.SESSION_EXPIRED;
                error = "Session '" + sessionId + "' has expired.";
                return false;
            }

            if (found.State == SessionState.Revoked
                || found.State == SessionState.Expired
                || found.State == SessionState.Closed)
            {
                code = ErrorCodes.SESSION_EXPIRED;
                error = "Session '" + sessionId + "' is no longer active (state: " + SessionStateToWireString(found.State) + ").";
                return false;
            }

            if (!string.IsNullOrEmpty(requiredAction))
            {
                if (found.AllowedActions == null || !found.AllowedActions.Contains(requiredAction))
                {
                    code = ErrorCodes.APPROVAL_DENIED;
                    error = "Action '" + requiredAction + "' is not permitted in session '" + sessionId + "'.";
                    return false;
                }
            }

            grant = found;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public bool ConsumeRefreshQuota(string sessionId, DateTime utcNow, out string code, out string error)
        {
            lock (_sync)
            {
                SessionGrant grant;
                if (!TryValidateActiveGrantLocked(sessionId, null, utcNow, out grant, out code, out error))
                {
                    return false;
                }

                if (!grant.AllowScopedRefresh)
                {
                    code = ErrorCodes.APPROVAL_DENIED;
                    error = "Scoped refresh is not enabled for session '" + sessionId + "'.";
                    return false;
                }

                if (grant.RemainingRefreshes <= 0)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = "Session '" + sessionId + "' has exhausted its scoped refresh quota.";
                    return false;
                }

                grant.RemainingRefreshes--;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool PauseOnSourceAmbiguity(string sessionId, string reason)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                return false;
            }

            lock (_sync)
            {
                SessionGrant grant;
                if (!_sessions.TryGetValue(sessionId, out grant))
                {
                    return false;
                }

                if (grant.State != SessionState.Active)
                {
                    return false;
                }

                grant.State = SessionState.Paused;
                grant.StateReason = string.IsNullOrEmpty(reason)
                    ? "Scoped source changed or became ambiguous; fresh user confirmation required."
                    : reason.Trim();
                return true;
            }
        }

        public bool ResumePausedSession(
            string sessionId,
            string updatedScopedSourceDescription,
            DateTime utcNow,
            out string code,
            out string error)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "sessionId cannot be empty.";
                return false;
            }

            lock (_sync)
            {
                SessionGrant grant;
                if (!_sessions.TryGetValue(sessionId, out grant))
                {
                    code = ErrorCodes.SESSION_EXPIRED;
                    error = "Session '" + sessionId + "' was not found.";
                    return false;
                }

                DateTime now = NormalizeUtc(utcNow);
                if (now >= grant.ExpiresAtUtc)
                {
                    grant.State = SessionState.Expired;
                    grant.StateReason = "Session TTL expired.";
                    CancelNonCommittedJobsForSessionLocked(sessionId, "Session TTL expired.");
                    code = ErrorCodes.SESSION_EXPIRED;
                    error = "Session '" + sessionId + "' has expired.";
                    return false;
                }

                if (grant.State != SessionState.Paused)
                {
                    code = grant.State == SessionState.Revoked || grant.State == SessionState.Expired || grant.State == SessionState.Closed
                        ? ErrorCodes.SESSION_EXPIRED
                        : ErrorCodes.INVALID_ARGUMENT;
                    error = "Session '" + sessionId + "' is not paused.";
                    return false;
                }

                // Note: Resuming does NOT extend ExpiresAtUtc!
                if (updatedScopedSourceDescription != null)
                {
                    grant.ScopedSourceDescription = updatedScopedSourceDescription.Trim();
                }
                grant.State = SessionState.Active;
                grant.StateReason = "Source re-confirmed by user.";
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool RevokeSession(string sessionId, string reason)
        {
            return InvalidateSessionInternal(sessionId, SessionState.Revoked, reason, "Session revoked.");
        }

        public bool EndSession(string sessionId, string reason)
        {
            return InvalidateSessionInternal(sessionId, SessionState.Closed, reason, "Session closed.");
        }

        private bool InvalidateSessionInternal(string sessionId, SessionState targetState, string reason, string defaultReason)
        {
            if (string.IsNullOrEmpty(sessionId))
            {
                return false;
            }

            string effectiveReason = string.IsNullOrEmpty(reason) ? defaultReason : reason.Trim();

            lock (_sync)
            {
                SessionGrant grant;
                if (!_sessions.TryGetValue(sessionId, out grant))
                {
                    return false;
                }

                if (grant.State != SessionState.Revoked
                    && grant.State != SessionState.Expired
                    && grant.State != SessionState.Closed)
                {
                    grant.State = targetState;
                    grant.StateReason = effectiveReason;
                }

                CancelNonCommittedJobsForSessionLocked(sessionId, effectiveReason);
                return true;
            }
        }

        public void RevokeAllOnDesktopLockOrExit(string reason)
        {
            string effectiveReason = string.IsNullOrEmpty(reason)
                ? "Desktop locked or application exiting."
                : reason.Trim();

            lock (_sync)
            {
                foreach (KeyValuePair<string, SessionGrant> kv in _sessions)
                {
                    SessionGrant grant = kv.Value;
                    if (grant.State == SessionState.AwaitingUser
                        || grant.State == SessionState.Active
                        || grant.State == SessionState.Paused)
                    {
                        grant.State = SessionState.Revoked;
                        grant.StateReason = effectiveReason;
                    }
                    CancelNonCommittedJobsForSessionLocked(grant.SessionId, effectiveReason);
                }
            }
        }

        public bool GetSessionStatus(
            string sessionId,
            DateTime utcNow,
            out JsonValue statusJson,
            out string code,
            out string error)
        {
            statusJson = null;
            if (string.IsNullOrEmpty(sessionId))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "sessionId cannot be empty.";
                return false;
            }

            lock (_sync)
            {
                SessionGrant grant;
                if (!_sessions.TryGetValue(sessionId, out grant))
                {
                    code = ErrorCodes.SESSION_EXPIRED;
                    error = "Session '" + sessionId + "' was not found.";
                    return false;
                }

                DateTime now = NormalizeUtc(utcNow);
                if (grant.State == SessionState.Active && now >= grant.ExpiresAtUtc)
                {
                    grant.State = SessionState.Expired;
                    grant.StateReason = "Session TTL expired.";
                    CancelNonCommittedJobsForSessionLocked(sessionId, "Session TTL expired.");
                }

                // Polling status NEVER extends ExpiresAtUtc.
                statusJson = grant.ToStatusJson(now);
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool TryCheckIdempotency(
            string sessionId,
            string requestId,
            string payloadHash,
            out JsonValue cachedResponse,
            out string code,
            out string error)
        {
            cachedResponse = null;
            if (string.IsNullOrEmpty(requestId))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "requestId is required for idempotency tracking.";
                return false;
            }

            string compositeKey = (sessionId ?? "") + "|" + requestId;
            lock (_sync)
            {
                IdempotencyEntry entry;
                if (_idempotencyCache.TryGetValue(compositeKey, out entry))
                {
                    if (string.Equals(entry.PayloadHash, payloadHash ?? "", StringComparison.Ordinal))
                    {
                        cachedResponse = entry.Response;
                        code = ErrorCodes.OK;
                        error = null;
                        return true;
                    }
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "requestId '" + requestId + "' was reused with a differing request payload.";
                    return false;
                }

                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public void RecordIdempotencyResult(string sessionId, string requestId, string payloadHash, JsonValue response)
        {
            if (string.IsNullOrEmpty(requestId) || response == null)
            {
                return;
            }

            string compositeKey = (sessionId ?? "") + "|" + requestId;
            lock (_sync)
            {
                if (_idempotencyCache.ContainsKey(compositeKey))
                {
                    return;
                }

                while (_idempotencyCache.Count >= IdempotencyCacheCapacity && _idempotencyOrder.Count > 0)
                {
                    string oldest = _idempotencyOrder.Dequeue();
                    _idempotencyCache.Remove(oldest);
                }

                IdempotencyEntry entry = new IdempotencyEntry();
                entry.Key = compositeKey;
                entry.PayloadHash = payloadHash ?? "";
                entry.Response = response;
                entry.RecordedAtUtc = DateTime.UtcNow;

                _idempotencyCache[compositeKey] = entry;
                _idempotencyOrder.Enqueue(compositeKey);
            }
        }

        public static string ComputePayloadHash(JsonValue payload)
        {
            string serialized = StrictJson.Serialize(payload ?? JsonValue.Null(), false);
            return CryptoHash.Sha256Hex(new UTF8Encoding(false).GetBytes(serialized));
        }

        public bool CreateJob(
            string sessionId,
            string command,
            string requestId,
            DateTime deadlineUtc,
            out JobRecord job,
            out string code,
            out string error)
        {
            job = null;

            if (string.IsNullOrEmpty(command) || command.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Job command cannot be empty.";
                return false;
            }
            if (string.IsNullOrEmpty(requestId) || requestId.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Job requestId cannot be empty.";
                return false;
            }

            string normalizedCommand = command.Trim();
            string normalizedReqId = requestId.Trim();

            lock (_sync)
            {
                DateTime now = DateTime.UtcNow;
                SessionGrant grant;
                if (!TryValidateActiveGrantLocked(sessionId, normalizedCommand, now, out grant, out code, out error))
                {
                    return false;
                }

                int activeJobs = 0;
                foreach (KeyValuePair<string, JobRecord> kv in _jobs)
                {
                    if (!kv.Value.IsTerminal)
                    {
                        activeJobs++;
                    }
                }

                if (activeJobs >= _maxConcurrentJobs)
                {
                    code = ErrorCodes.BUSY;
                    error = "Maximum concurrent jobs limit (" + _maxConcurrentJobs.ToString(CultureInfo.InvariantCulture) + ") reached.";
                    return false;
                }

                PruneTerminalJobsLocked();

                string jobId = "job_" + GenerateRandomHex(8);
                while (_jobs.ContainsKey(jobId))
                {
                    jobId = "job_" + GenerateRandomHex(8);
                }

                JobRecord created = new JobRecord();
                created.JobId = jobId;
                created.SessionId = sessionId;
                created.Command = normalizedCommand;
                created.RequestId = normalizedReqId;
                created.State = JobState.Queued;
                created.CreatedAtUtc = now;
                created.UpdatedAtUtc = now;
                created.DeadlineUtc = NormalizeUtc(deadlineUtc);
                created.ProgressMessage = "Queued.";
                created.Artifacts = new List<ArtifactReceipt>();
                created.Committed = false;

                _jobs[jobId] = created;
                job = created;
                code = ErrorCodes.ACCEPTED;
                error = null;
                return true;
            }
        }

        public bool TransitionJob(
            string jobId,
            JobState newState,
            string progress,
            string code,
            string subcode,
            string message,
            JsonValue data,
            List<ArtifactReceipt> artifacts)
        {
            if (string.IsNullOrEmpty(jobId))
            {
                return false;
            }

            lock (_sync)
            {
                JobRecord job;
                if (!_jobs.TryGetValue(jobId, out job))
                {
                    return false;
                }

                if (job.IsTerminal)
                {
                    return false;
                }

                job.State = newState;
                job.UpdatedAtUtc = DateTime.UtcNow;
                if (progress != null)
                {
                    job.ProgressMessage = progress;
                }
                if (code != null)
                {
                    job.ResultCode = code;
                }
                if (subcode != null)
                {
                    job.ResultSubcode = subcode;
                }
                if (message != null)
                {
                    job.ResultMessage = message;
                }
                if (data != null)
                {
                    job.ResultData = data;
                }
                if (artifacts != null)
                {
                    job.Artifacts = new List<ArtifactReceipt>(artifacts);
                }

                if (newState == JobState.Completed || newState == JobState.Partial)
                {
                    job.Committed = true;
                }
                else if (newState == JobState.Cancelled && !job.Committed)
                {
                    job.Artifacts = new List<ArtifactReceipt>();
                }

                return true;
            }
        }

        public bool MarkJobCommitted(string jobId)
        {
            if (string.IsNullOrEmpty(jobId))
            {
                return false;
            }

            lock (_sync)
            {
                JobRecord job;
                if (!_jobs.TryGetValue(jobId, out job))
                {
                    return false;
                }

                if (job.State == JobState.Cancelled || job.State == JobState.Failed)
                {
                    return false;
                }

                job.Committed = true;
                job.UpdatedAtUtc = DateTime.UtcNow;
                return true;
            }
        }

        public bool CancelJob(
            string jobId,
            string sessionId,
            out JobRecord job,
            out string code,
            out string error)
        {
            job = null;
            if (string.IsNullOrEmpty(jobId) || string.IsNullOrEmpty(sessionId))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Both jobId and sessionId are required.";
                return false;
            }

            lock (_sync)
            {
                JobRecord found;
                if (!_jobs.TryGetValue(jobId, out found)
                    || !string.Equals(found.SessionId, sessionId, StringComparison.Ordinal))
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Job '" + jobId + "' was not found in session '" + sessionId + "'.";
                    return false;
                }

                if (found.Committed || found.IsTerminal)
                {
                    // Do NOT claim rollback or clear committed artifacts; report actual state honestly.
                    job = found;
                    if (found.Committed)
                    {
                        code = ErrorCodes.REVISION_CONFLICT;
                        error = "Job '" + jobId + "' already committed (state: "
                            + JobStateToWireString(found.State)
                            + ") and cannot be rolled back.";
                        return false;
                    }

                    if (found.State == JobState.Cancelled)
                    {
                        code = ErrorCodes.OK;
                        error = null;
                        return true;
                    }

                    code = found.ResultCode ?? ErrorCodes.INTERNAL_ERROR;
                    error = "Job '" + jobId + "' already ended in terminal state '" + JobStateToWireString(found.State) + "'.";
                    return false;
                }

                found.State = JobState.Cancelled;
                found.UpdatedAtUtc = DateTime.UtcNow;
                found.ProgressMessage = "Cancelled.";
                found.ResultCode = ErrorCodes.CANCELLED;
                found.ResultSubcode = null;
                found.ResultMessage = "Job cancelled prior to commit.";
                found.ResultData = null;
                found.Artifacts = new List<ArtifactReceipt>();
                found.Committed = false;

                job = found;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool GetJob(
            string jobId,
            string sessionId,
            out JobRecord job,
            out string code,
            out string error)
        {
            job = null;
            if (string.IsNullOrEmpty(jobId) || string.IsNullOrEmpty(sessionId))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Both jobId and sessionId are required.";
                return false;
            }

            lock (_sync)
            {
                JobRecord found;
                if (!_jobs.TryGetValue(jobId, out found)
                    || !string.Equals(found.SessionId, sessionId, StringComparison.Ordinal))
                {
                    // Strictly scoped to sessionId; never leak jobs from other sessions.
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Job '" + jobId + "' was not found in session '" + sessionId + "'.";
                    return false;
                }

                job = found;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        private void CancelNonCommittedJobsForSessionLocked(string sessionId, string reason)
        {
            DateTime now = DateTime.UtcNow;
            foreach (KeyValuePair<string, JobRecord> kv in _jobs)
            {
                JobRecord job = kv.Value;
                if (!string.Equals(job.SessionId, sessionId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!job.Committed && !job.IsTerminal)
                {
                    job.State = JobState.Cancelled;
                    job.UpdatedAtUtc = now;
                    job.ProgressMessage = "Cancelled.";
                    job.ResultCode = ErrorCodes.CANCELLED;
                    job.ResultSubcode = null;
                    job.ResultMessage = string.IsNullOrEmpty(reason) ? "Cancelled due to session termination." : reason;
                    job.ResultData = null;
                    job.Artifacts = new List<ArtifactReceipt>();
                    job.Committed = false;
                }
            }
        }

        private void PruneClosedOrExpiredSessionsLocked(DateTime now)
        {
            if (_sessions.Count < MaxTrackedSessions)
            {
                return;
            }

            List<string> toRemove = new List<string>();
            foreach (KeyValuePair<string, SessionGrant> kv in _sessions)
            {
                SessionGrant g = kv.Value;
                if (g.State == SessionState.Revoked || g.State == SessionState.Expired || g.State == SessionState.Closed)
                {
                    if ((now - g.ExpiresAtUtc).TotalMinutes > 5)
                    {
                        toRemove.Add(kv.Key);
                    }
                }
            }

            for (int i = 0; i < toRemove.Count; i++)
            {
                _sessions.Remove(toRemove[i]);
            }
        }

        private void PruneTerminalJobsLocked()
        {
            if (_jobs.Count < MaxTrackedTerminalJobs)
            {
                return;
            }

            List<JobRecord> terminal = new List<JobRecord>();
            foreach (KeyValuePair<string, JobRecord> kv in _jobs)
            {
                if (kv.Value.IsTerminal)
                {
                    terminal.Add(kv.Value);
                }
            }

            terminal.Sort(delegate(JobRecord a, JobRecord b)
            {
                return DateTime.Compare(a.UpdatedAtUtc, b.UpdatedAtUtc);
            });

            int removeCount = terminal.Count / 2;
            for (int i = 0; i < removeCount; i++)
            {
                _jobs.Remove(terminal[i].JobId);
            }
        }

        internal static DateTime NormalizeUtc(DateTime dt)
        {
            if (dt.Kind == DateTimeKind.Utc)
            {
                return dt;
            }
            if (dt.Kind == DateTimeKind.Unspecified)
            {
                return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
            }
            return dt.ToUniversalTime();
        }

        internal static string FormatUtc(DateTime dt)
        {
            return NormalizeUtc(dt).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        }

        public static string SessionStateToWireString(SessionState state)
        {
            switch (state)
            {
                case SessionState.AwaitingUser: return "awaiting_user";
                case SessionState.Active: return "active";
                case SessionState.Paused: return "paused";
                case SessionState.Revoked: return "revoked";
                case SessionState.Expired: return "expired";
                case SessionState.Closed: return "closed";
                default: return "closed";
            }
        }

        public static string JobStateToWireString(JobState state)
        {
            switch (state)
            {
                case JobState.Queued: return "queued";
                case JobState.AwaitingUser: return "awaiting_user";
                case JobState.Running: return "running";
                case JobState.Finalizing: return "finalizing";
                case JobState.Completed: return "completed";
                case JobState.Failed: return "failed";
                case JobState.Cancelled: return "cancelled";
                case JobState.Partial: return "partial";
                default: return "failed";
            }
        }

        private static string SanitizeUntrustedCallerLabel(string callerLabel)
        {
            if (string.IsNullOrEmpty(callerLabel))
            {
                return "External automation caller";
            }

            StringBuilder sb = new StringBuilder();
            int limit = 256;
            for (int i = 0; i < callerLabel.Length && sb.Length < limit; i++)
            {
                char c = callerLabel[i];
                if (c < 0x20 || c == 0x7F)
                {
                    sb.Append(' ');
                }
                else
                {
                    sb.Append(c);
                }
            }

            string trimmed = sb.ToString().Trim();
            return trimmed.Length == 0 ? "External automation caller" : trimmed;
        }

        private static string GenerateRandomHex(int byteCount)
        {
            byte[] buf = new byte[byteCount];
            using (RNGCryptoServiceProvider rng = new RNGCryptoServiceProvider())
            {
                rng.GetBytes(buf);
            }
            StringBuilder sb = new StringBuilder(byteCount * 2);
            for (int i = 0; i < buf.Length; i++)
            {
                sb.Append(buf[i].ToString("x2", CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }
    }
}
