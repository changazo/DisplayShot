using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Text;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public enum PinKind
    {
        Image = 0,
        TextCard = 1,
        ColorSwatch = 2
    }

    public enum PinFollowMode
    {
        StaticSnapshot = 0,
        FollowSession = 1
    }

    public enum PinOwnerKind
    {
        User = 0,
        AgentSession = 1
    }

    public sealed class PinRecord
    {
        public PinRecord()
        {
            FollowMode = PinFollowMode.StaticSnapshot;
            AspectLocked = true;
            Zoom = 1.0;
            Opacity = 1.0;
            Visible = true;
            ClickThrough = false;
            ClosedByUser = false;
            AdoptedByUser = false;
        }

        public string PinId { get; set; }
        public PinKind Kind { get; set; }
        public PinOwnerKind OwnerKind { get; set; }
        public string OwnerSessionId { get; set; }
        public string DocumentId { get; set; }
        public int DocumentRevision { get; set; }
        public PinFollowMode FollowMode { get; set; }
        public string SourceArtifactPath { get; set; }
        public string TextContent { get; set; }
        public string SwatchColorHex { get; set; }
        public IntRect Bounds { get; set; }
        public int OriginalWidthPx { get; set; }
        public int OriginalHeightPx { get; set; }
        public bool AspectLocked { get; set; }
        public double Zoom { get; set; }
        public double Opacity { get; set; }
        public bool Visible { get; set; }
        public bool ClickThrough { get; set; }
        public bool ClosedByUser { get; set; }
        public bool AdoptedByUser { get; set; }
        public string CreatedAtUtc { get; set; }
        public string UpdatedAtUtc { get; set; }

        internal bool ClosedInternal { get; set; }

        public PinRecord Clone()
        {
            PinRecord copy = new PinRecord();
            copy.PinId = PinId;
            copy.Kind = Kind;
            copy.OwnerKind = OwnerKind;
            copy.OwnerSessionId = OwnerSessionId;
            copy.DocumentId = DocumentId;
            copy.DocumentRevision = DocumentRevision;
            copy.FollowMode = FollowMode;
            copy.SourceArtifactPath = SourceArtifactPath;
            copy.TextContent = TextContent;
            copy.SwatchColorHex = SwatchColorHex;
            copy.Bounds = Bounds;
            copy.OriginalWidthPx = OriginalWidthPx;
            copy.OriginalHeightPx = OriginalHeightPx;
            copy.AspectLocked = AspectLocked;
            copy.Zoom = Zoom;
            copy.Opacity = Opacity;
            copy.Visible = Visible;
            copy.ClickThrough = ClickThrough;
            copy.ClosedByUser = ClosedByUser;
            copy.AdoptedByUser = AdoptedByUser;
            copy.CreatedAtUtc = CreatedAtUtc;
            copy.UpdatedAtUtc = UpdatedAtUtc;
            copy.ClosedInternal = ClosedInternal;
            return copy;
        }

        public JsonValue ToJson()
        {
            JsonValue obj = JsonValue.Object();
            obj.Set("pinId", JsonValue.FromString(PinId ?? ""));
            obj.Set("kind", JsonValue.FromString(FormatKind(Kind)));
            obj.Set("ownerKind", JsonValue.FromString(OwnerKind == PinOwnerKind.User ? "user" : "agent_session"));
            obj.Set("ownerSessionId", OwnerSessionId != null ? JsonValue.FromString(OwnerSessionId) : JsonValue.Null());
            obj.Set("documentId", DocumentId != null ? JsonValue.FromString(DocumentId) : JsonValue.Null());
            obj.Set("documentRevision", JsonValue.FromInt(DocumentRevision));
            obj.Set("followMode", JsonValue.FromString(FollowMode == PinFollowMode.FollowSession ? "follow_session" : "static_snapshot"));
            obj.Set("sourceArtifactPath", SourceArtifactPath != null ? JsonValue.FromString(SourceArtifactPath) : JsonValue.Null());
            obj.Set("textContent", TextContent != null ? JsonValue.FromString(TextContent) : JsonValue.Null());
            obj.Set("swatchColorHex", SwatchColorHex != null ? JsonValue.FromString(SwatchColorHex) : JsonValue.Null());

            JsonValue boundsObj = JsonValue.Object();
            boundsObj.Set("x", JsonValue.FromInt(Bounds.X));
            boundsObj.Set("y", JsonValue.FromInt(Bounds.Y));
            boundsObj.Set("width", JsonValue.FromInt(Bounds.Width));
            boundsObj.Set("height", JsonValue.FromInt(Bounds.Height));
            obj.Set("bounds", boundsObj);

            obj.Set("originalWidthPx", JsonValue.FromInt(OriginalWidthPx));
            obj.Set("originalHeightPx", JsonValue.FromInt(OriginalHeightPx));
            obj.Set("aspectLocked", JsonValue.FromBool(AspectLocked));
            obj.Set("zoom", JsonValue.FromDouble(Zoom));
            obj.Set("opacity", JsonValue.FromDouble(Opacity));
            obj.Set("visible", JsonValue.FromBool(Visible));
            obj.Set("clickThrough", JsonValue.FromBool(ClickThrough));
            obj.Set("closedByUser", JsonValue.FromBool(ClosedByUser));
            obj.Set("adoptedByUser", JsonValue.FromBool(AdoptedByUser));
            obj.Set("createdAtUtc", CreatedAtUtc != null ? JsonValue.FromString(CreatedAtUtc) : JsonValue.Null());
            obj.Set("updatedAtUtc", UpdatedAtUtc != null ? JsonValue.FromString(UpdatedAtUtc) : JsonValue.Null());
            return obj;
        }

        private static string FormatKind(PinKind kind)
        {
            switch (kind)
            {
                case PinKind.Image:
                    return "image";
                case PinKind.TextCard:
                    return "text_card";
                case PinKind.ColorSwatch:
                    return "color_swatch";
                default:
                    return "image";
            }
        }
    }

    public sealed class PinStateStore
    {
        public const int DefaultMaxAgentPinsPerSession = 8;
        public const double MinZoom = 0.25;
        public const double MaxZoom = 4.0;
        public const double MinOpacity = 0.15;
        public const double MaxOpacity = 1.0;
        public const int MinVisiblePixelsOnMonitor = 40;

        private readonly object _sync = new object();
        private readonly List<PinRecord> _pins = new List<PinRecord>();
        private int _nextPinSeq;
        private int _maxAgentPinsPerSession;
        private bool _recoveryRouteAvailable;

        public PinStateStore()
        {
            _maxAgentPinsPerSession = DefaultMaxAgentPinsPerSession;
            _recoveryRouteAvailable = false;
        }

        public object SyncRoot
        {
            get { return _sync; }
        }

        public int MaxAgentPinsPerSession
        {
            get
            {
                lock (_sync)
                {
                    return _maxAgentPinsPerSession;
                }
            }
            set
            {
                lock (_sync)
                {
                    _maxAgentPinsPerSession = value < 0 ? 0 : value;
                }
            }
        }

        public bool RecoveryRouteAvailable
        {
            get
            {
                lock (_sync)
                {
                    return _recoveryRouteAvailable;
                }
            }
            set
            {
                lock (_sync)
                {
                    _recoveryRouteAvailable = value;
                    if (!value)
                    {
                        DisableAllClickThroughLocked();
                    }
                }
            }
        }

        public bool CreatePin(
            PinKind kind,
            PinOwnerKind owner,
            string sessionId,
            string docId,
            int docRevision,
            PinFollowMode followMode,
            string imagePath,
            string textContent,
            string swatchHex,
            IntRect bounds,
            int origW,
            int origH,
            out PinRecord pin,
            out string code,
            out string error)
        {
            return CreatePin(
                kind,
                owner,
                sessionId,
                docId,
                docRevision,
                followMode,
                false,
                imagePath,
                textContent,
                swatchHex,
                bounds,
                origW,
                origH,
                out pin,
                out code,
                out error);
        }

        public bool CreatePin(
            PinKind kind,
            PinOwnerKind owner,
            string sessionId,
            string docId,
            int docRevision,
            PinFollowMode followMode,
            bool explicitFollowOptIn,
            string imagePath,
            string textContent,
            string swatchHex,
            IntRect bounds,
            int origW,
            int origH,
            out PinRecord pin,
            out string code,
            out string error)
        {
            pin = null;

            if (kind != PinKind.Image && kind != PinKind.TextCard && kind != PinKind.ColorSwatch)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Unsupported pin kind.";
                return false;
            }

            if (owner != PinOwnerKind.User && owner != PinOwnerKind.AgentSession)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Unsupported pin owner kind.";
                return false;
            }

            string effectiveSessionId = null;
            if (owner == PinOwnerKind.AgentSession)
            {
                if (string.IsNullOrEmpty(sessionId) || sessionId.Trim().Length == 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "AgentSession pin requires a non-empty sessionId.";
                    return false;
                }
                effectiveSessionId = sessionId.Trim();
            }

            if (bounds.IsEmpty)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Pin bounds must have positive width and height.";
                return false;
            }

            if (docRevision < 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Document revision cannot be negative.";
                return false;
            }

            string resolvedImagePath = null;
            if (!string.IsNullOrEmpty(imagePath))
            {
                string pathErr;
                if (!PathSafety.TryResolveLocalPath(imagePath, out resolvedImagePath, out pathErr))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Invalid source artifact path: " + pathErr;
                    return false;
                }
            }

            string normalizedText = textContent;
            if (kind == PinKind.TextCard)
            {
                if (normalizedText == null)
                {
                    normalizedText = "";
                }
                if (normalizedText.Length > ResourceBudgets.MaxTextLength)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "TextCard content length {0} exceeds maximum {1}.",
                        normalizedText.Length,
                        ResourceBudgets.MaxTextLength);
                    return false;
                }
            }

            string normalizedHex = null;
            if (kind == PinKind.ColorSwatch)
            {
                Color parsedColor;
                if (!TryParseHexColor(swatchHex, out parsedColor, out normalizedHex))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "ColorSwatch pin requires a valid hex color (#RRGGBB or #AARRGGBB).";
                    return false;
                }
            }
            else if (!string.IsNullOrEmpty(swatchHex))
            {
                normalizedHex = swatchHex.Trim();
            }

            PinFollowMode effectiveFollowMode = PinFollowMode.StaticSnapshot;
            if (followMode == PinFollowMode.FollowSession)
            {
                if (owner == PinOwnerKind.User || explicitFollowOptIn)
                {
                    effectiveFollowMode = PinFollowMode.FollowSession;
                }
                else
                {
                    effectiveFollowMode = PinFollowMode.StaticSnapshot;
                }
            }

            int effectiveOrigW = origW > 0 ? origW : bounds.Width;
            int effectiveOrigH = origH > 0 ? origH : bounds.Height;

            lock (_sync)
            {
                if (owner == PinOwnerKind.AgentSession)
                {
                    int activeCount = CountActiveAgentPinsForSessionLocked(effectiveSessionId);
                    if (activeCount >= _maxAgentPinsPerSession)
                    {
                        code = ErrorCodes.LIMIT_EXCEEDED;
                        error = string.Format(
                            CultureInfo.InvariantCulture,
                            "Agent session '{0}' has reached the maximum of {1} active pins.",
                            effectiveSessionId,
                            _maxAgentPinsPerSession);
                        return false;
                    }
                }

                _nextPinSeq++;
                string now = NowUtcString();
                PinRecord created = new PinRecord();
                created.PinId = "pin_" + _nextPinSeq.ToString(CultureInfo.InvariantCulture);
                created.Kind = kind;
                created.OwnerKind = owner;
                created.OwnerSessionId = effectiveSessionId;
                created.DocumentId = string.IsNullOrEmpty(docId) ? null : docId.Trim();
                created.DocumentRevision = docRevision;
                created.FollowMode = effectiveFollowMode;
                created.SourceArtifactPath = resolvedImagePath;
                created.TextContent = normalizedText;
                created.SwatchColorHex = normalizedHex;
                created.Bounds = bounds;
                created.OriginalWidthPx = effectiveOrigW;
                created.OriginalHeightPx = effectiveOrigH;
                created.AspectLocked = true;
                created.Zoom = 1.0;
                created.Opacity = 1.0;
                created.Visible = true;
                created.ClickThrough = false;
                created.ClosedByUser = false;
                created.AdoptedByUser = false;
                created.CreatedAtUtc = now;
                created.UpdatedAtUtc = now;
                created.ClosedInternal = false;

                _pins.Add(created);
                pin = created.Clone();
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public bool TryUpdatePin(
            string pinId,
            PinOwnerKind actor,
            string actorSessionId,
            IntRect? newBounds,
            double? opacity,
            double? zoom,
            bool? visible,
            bool? clickThrough,
            int? newDocRevision,
            string newImagePath,
            out PinRecord updated,
            out string code,
            out string error)
        {
            updated = null;

            if (string.IsNullOrEmpty(pinId) || pinId.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Pin ID cannot be empty.";
                return false;
            }

            if (opacity.HasValue && (double.IsNaN(opacity.Value) || double.IsInfinity(opacity.Value)))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Opacity must be a finite number.";
                return false;
            }

            if (zoom.HasValue && (double.IsNaN(zoom.Value) || double.IsInfinity(zoom.Value)))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Zoom must be a finite number.";
                return false;
            }

            if (newBounds.HasValue && newBounds.Value.IsEmpty)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Pin bounds must have positive width and height.";
                return false;
            }

            if (newDocRevision.HasValue && newDocRevision.Value < 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Document revision cannot be negative.";
                return false;
            }

            string resolvedNewImagePath = null;
            if (!string.IsNullOrEmpty(newImagePath))
            {
                string pathErr;
                if (!PathSafety.TryResolveLocalPath(newImagePath, out resolvedNewImagePath, out pathErr))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Invalid image path: " + pathErr;
                    return false;
                }
            }

            lock (_sync)
            {
                PinRecord target = FindPinByIdLocked(pinId.Trim());
                if (target == null)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Pin '" + pinId + "' does not exist.";
                    return false;
                }

                if (target.ClosedByUser)
                {
                    code = ErrorCodes.PIN_CLOSED;
                    error = "Pin '" + pinId + "' was closed by the user and cannot be modified or recreated.";
                    return false;
                }

                if (target.ClosedInternal)
                {
                    code = ErrorCodes.PIN_CLOSED;
                    error = "Pin '" + pinId + "' is closed.";
                    return false;
                }

                if (!HasMutationPermissionLocked(target, actor, actorSessionId, out code, out error))
                {
                    return false;
                }

                if (clickThrough.HasValue && clickThrough.Value && !_recoveryRouteAvailable)
                {
                    code = ErrorCodes.UNSUPPORTED_FEATURE;
                    error = "Click-through mode cannot be enabled without an active tray icon or unconflicted recovery hotkey.";
                    return false;
                }

                if (opacity.HasValue)
                {
                    target.Opacity = ClampDouble(opacity.Value, MinOpacity, MaxOpacity);
                }

                if (zoom.HasValue)
                {
                    target.Zoom = ClampDouble(zoom.Value, MinZoom, MaxZoom);
                }

                if (newBounds.HasValue)
                {
                    IntRect requested = newBounds.Value;
                    if (target.AspectLocked && (requested.Width != target.Bounds.Width || requested.Height != target.Bounds.Height))
                    {
                        target.Bounds = PreserveAspectRatioBounds(target, requested);
                    }
                    else
                    {
                        target.Bounds = requested;
                    }
                }
                else if (zoom.HasValue && target.OriginalWidthPx > 0 && target.OriginalHeightPx > 0)
                {
                    int zoomedW = Math.Max(1, (int)Math.Round(target.OriginalWidthPx * target.Zoom));
                    int zoomedH = Math.Max(1, (int)Math.Round(target.OriginalHeightPx * target.Zoom));
                    target.Bounds = new IntRect(target.Bounds.X, target.Bounds.Y, zoomedW, zoomedH);
                }

                if (visible.HasValue)
                {
                    target.Visible = visible.Value;
                }

                if (clickThrough.HasValue)
                {
                    target.ClickThrough = clickThrough.Value;
                }

                if (newDocRevision.HasValue)
                {
                    target.DocumentRevision = newDocRevision.Value;
                }

                if (resolvedNewImagePath != null)
                {
                    target.SourceArtifactPath = resolvedNewImagePath;
                }

                target.UpdatedAtUtc = NowUtcString();
                updated = target.Clone();
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public bool TrySetFollowMode(
            string pinId,
            PinOwnerKind actor,
            string actorSessionId,
            PinFollowMode followMode,
            bool explicitUserOptIn,
            out PinRecord updated,
            out string code,
            out string error)
        {
            updated = null;
            if (string.IsNullOrEmpty(pinId) || pinId.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Pin ID cannot be empty.";
                return false;
            }

            lock (_sync)
            {
                PinRecord target = FindPinByIdLocked(pinId.Trim());
                if (target == null)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Pin '" + pinId + "' does not exist.";
                    return false;
                }
                if (target.ClosedByUser || target.ClosedInternal)
                {
                    code = ErrorCodes.PIN_CLOSED;
                    error = "Pin '" + pinId + "' is closed.";
                    return false;
                }
                if (!HasMutationPermissionLocked(target, actor, actorSessionId, out code, out error))
                {
                    return false;
                }
                if (followMode == PinFollowMode.FollowSession && actor == PinOwnerKind.AgentSession && !explicitUserOptIn)
                {
                    code = ErrorCodes.APPROVAL_REQUIRED;
                    error = "FollowSession mode requires explicit user opt-in.";
                    return false;
                }

                target.FollowMode = followMode;
                target.UpdatedAtUtc = NowUtcString();
                updated = target.Clone();
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public void OnRecoveryRouteLost()
        {
            lock (_sync)
            {
                _recoveryRouteAvailable = false;
                DisableAllClickThroughLocked();
            }
        }

        public bool UserAdoptPin(string pinId)
        {
            PinRecord ignored;
            string code;
            string error;
            return UserAdoptPin(pinId, out ignored, out code, out error);
        }

        public bool UserAdoptPin(string pinId, out PinRecord adopted, out string code, out string error)
        {
            adopted = null;
            if (string.IsNullOrEmpty(pinId) || pinId.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Pin ID cannot be empty.";
                return false;
            }

            lock (_sync)
            {
                PinRecord target = FindPinByIdLocked(pinId.Trim());
                if (target == null)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Pin '" + pinId + "' does not exist.";
                    return false;
                }

                if (target.ClosedByUser || target.ClosedInternal)
                {
                    code = ErrorCodes.PIN_CLOSED;
                    error = "Pin '" + pinId + "' is closed and cannot be adopted.";
                    return false;
                }

                target.OwnerKind = PinOwnerKind.User;
                target.OwnerSessionId = null;
                target.AdoptedByUser = true;
                target.UpdatedAtUtc = NowUtcString();
                adopted = target.Clone();
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public bool ClosePin(string pinId, PinOwnerKind actor, string actorSessionId, out string code, out string error)
        {
            if (string.IsNullOrEmpty(pinId) || pinId.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Pin ID cannot be empty.";
                return false;
            }

            lock (_sync)
            {
                PinRecord target = FindPinByIdLocked(pinId.Trim());
                if (target == null)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Pin '" + pinId + "' does not exist.";
                    return false;
                }

                if (actor == PinOwnerKind.User)
                {
                    target.ClosedByUser = true;
                    target.ClosedInternal = true;
                    target.Visible = false;
                    target.ClickThrough = false;
                    target.UpdatedAtUtc = NowUtcString();
                    code = ErrorCodes.OK;
                    error = null;
                    return true;
                }

                if (target.ClosedByUser)
                {
                    code = ErrorCodes.PIN_CLOSED;
                    error = "Pin '" + pinId + "' was closed by the user.";
                    return false;
                }

                if (target.ClosedInternal)
                {
                    code = ErrorCodes.PIN_CLOSED;
                    error = "Pin '" + pinId + "' is already closed.";
                    return false;
                }

                if (!HasMutationPermissionLocked(target, actor, actorSessionId, out code, out error))
                {
                    return false;
                }

                target.ClosedInternal = true;
                target.Visible = false;
                target.ClickThrough = false;
                target.UpdatedAtUtc = NowUtcString();
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public int CloseAllForSession(string sessionId)
        {
            if (string.IsNullOrEmpty(sessionId) || sessionId.Trim().Length == 0)
            {
                return 0;
            }

            string targetSession = sessionId.Trim();
            int closedCount = 0;

            lock (_sync)
            {
                string now = NowUtcString();
                for (int i = 0; i < _pins.Count; i++)
                {
                    PinRecord p = _pins[i];
                    if (p.ClosedByUser || p.ClosedInternal)
                    {
                        continue;
                    }
                    if (p.AdoptedByUser || p.OwnerKind != PinOwnerKind.AgentSession)
                    {
                        continue;
                    }
                    if (!string.Equals(p.OwnerSessionId, targetSession, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    p.ClosedInternal = true;
                    p.Visible = false;
                    p.ClickThrough = false;
                    p.UpdatedAtUtc = now;
                    closedCount++;
                }
            }

            return closedCount;
        }

        public int SetAllVisible(bool visible, PinOwnerKind actor, string actorSessionId)
        {
            if (actor == PinOwnerKind.AgentSession && (string.IsNullOrEmpty(actorSessionId) || actorSessionId.Trim().Length == 0))
            {
                return 0;
            }

            string sessionFilter = actorSessionId != null ? actorSessionId.Trim() : null;
            int updatedCount = 0;

            lock (_sync)
            {
                string now = NowUtcString();
                for (int i = 0; i < _pins.Count; i++)
                {
                    PinRecord p = _pins[i];
                    if (p.ClosedByUser || p.ClosedInternal)
                    {
                        continue;
                    }

                    if (actor == PinOwnerKind.AgentSession)
                    {
                        if (p.AdoptedByUser || p.OwnerKind != PinOwnerKind.AgentSession)
                        {
                            continue;
                        }
                        if (!string.Equals(p.OwnerSessionId, sessionFilter, StringComparison.Ordinal))
                        {
                            continue;
                        }
                    }

                    p.Visible = visible;
                    p.UpdatedAtUtc = now;
                    updatedCount++;
                }
            }

            return updatedCount;
        }

        public int RecoverOffscreenPins(IntRect[] currentMonitors)
        {
            if (currentMonitors == null || currentMonitors.Length == 0)
            {
                return 0;
            }

            IntRect primary = IntRect.Empty;
            for (int i = 0; i < currentMonitors.Length; i++)
            {
                if (!currentMonitors[i].IsEmpty)
                {
                    primary = currentMonitors[i];
                    break;
                }
            }
            if (primary.IsEmpty)
            {
                return 0;
            }

            int recoveredCount = 0;

            lock (_sync)
            {
                string now = NowUtcString();
                for (int i = 0; i < _pins.Count; i++)
                {
                    PinRecord p = _pins[i];
                    if (p.ClosedByUser || p.ClosedInternal)
                    {
                        continue;
                    }

                    if (HasSufficientVisibility(p.Bounds, currentMonitors))
                    {
                        continue;
                    }

                    int w = Math.Max(1, p.Bounds.Width);
                    int h = Math.Max(1, p.Bounds.Height);
                    int targetX;
                    int targetY;

                    if (w >= primary.Width)
                    {
                        targetX = primary.X;
                    }
                    else
                    {
                        targetX = Math.Max(primary.X, Math.Min(p.Bounds.X, primary.Right - w));
                    }

                    if (h >= primary.Height)
                    {
                        targetY = primary.Y;
                    }
                    else
                    {
                        targetY = Math.Max(primary.Y, Math.Min(p.Bounds.Y, primary.Bottom - h));
                    }

                    p.Bounds = new IntRect(targetX, targetY, w, h);
                    p.UpdatedAtUtc = now;
                    recoveredCount++;
                }
            }

            return recoveredCount;
        }

        public List<PinRecord> ListPins(PinOwnerKind actor, string actorSessionId)
        {
            List<PinRecord> result = new List<PinRecord>();
            if (actor == PinOwnerKind.AgentSession && (string.IsNullOrEmpty(actorSessionId) || actorSessionId.Trim().Length == 0))
            {
                return result;
            }

            string sessionFilter = actorSessionId != null ? actorSessionId.Trim() : null;

            lock (_sync)
            {
                for (int i = 0; i < _pins.Count; i++)
                {
                    PinRecord p = _pins[i];
                    if (p.ClosedByUser || p.ClosedInternal)
                    {
                        continue;
                    }

                    if (actor == PinOwnerKind.AgentSession)
                    {
                        if (p.AdoptedByUser || p.OwnerKind != PinOwnerKind.AgentSession)
                        {
                            continue;
                        }
                        if (!string.Equals(p.OwnerSessionId, sessionFilter, StringComparison.Ordinal))
                        {
                            continue;
                        }
                    }

                    result.Add(p.Clone());
                }
            }

            return result;
        }

        public bool TryGetPin(string pinId, PinOwnerKind actor, string actorSessionId, out PinRecord pin, out string code, out string error)
        {
            pin = null;
            if (string.IsNullOrEmpty(pinId) || pinId.Trim().Length == 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Pin ID cannot be empty.";
                return false;
            }

            lock (_sync)
            {
                PinRecord target = FindPinByIdLocked(pinId.Trim());
                if (target == null)
                {
                    code = ErrorCodes.STALE_HANDLE;
                    error = "Pin '" + pinId + "' does not exist.";
                    return false;
                }
                if (target.ClosedByUser)
                {
                    code = ErrorCodes.PIN_CLOSED;
                    error = "Pin '" + pinId + "' was closed by the user.";
                    return false;
                }
                if (target.ClosedInternal)
                {
                    code = ErrorCodes.PIN_CLOSED;
                    error = "Pin '" + pinId + "' is closed.";
                    return false;
                }
                if (actor == PinOwnerKind.AgentSession)
                {
                    if (!HasMutationPermissionLocked(target, actor, actorSessionId, out code, out error))
                    {
                        return false;
                    }
                }
                pin = target.Clone();
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public Bitmap RenderCardBitmap(PinRecord pin)
        {
            if (pin == null)
            {
                throw new ArgumentNullException("pin");
            }

            int width = pin.Bounds.Width > 0 ? pin.Bounds.Width : (pin.OriginalWidthPx > 0 ? pin.OriginalWidthPx : 320);
            int height = pin.Bounds.Height > 0 ? pin.Bounds.Height : (pin.OriginalHeightPx > 0 ? pin.OriginalHeightPx : (pin.Kind == PinKind.ColorSwatch ? 140 : 180));
            width = Math.Max(64, Math.Min(width, 4096));
            height = Math.Max(48, Math.Min(height, 4096));

            Bitmap bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            try
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                    Color bgColor = Color.FromArgb(255, 28, 30, 36);
                    Color surfaceColor = Color.FromArgb(255, 36, 39, 47);
                    Color borderColor = Color.FromArgb(255, 62, 68, 82);
                    Color primaryText = Color.FromArgb(255, 243, 244, 246);
                    Color secondaryText = Color.FromArgb(255, 156, 163, 175);
                    Color accentColor = Color.FromArgb(255, 59, 130, 246);

                    g.Clear(bgColor);

                    using (SolidBrush cardBrush = new SolidBrush(surfaceColor))
                    using (Pen borderPen = new Pen(borderColor, 1.0f))
                    {
                        g.FillRectangle(cardBrush, 1, 1, width - 2, height - 2);
                        g.DrawRectangle(borderPen, 0, 0, width - 1, height - 1);
                    }

                    if (pin.Kind == PinKind.ColorSwatch)
                    {
                        RenderColorSwatchContent(g, width, height, pin.SwatchColorHex, borderColor, primaryText, secondaryText);
                    }
                    else
                    {
                        RenderTextCardContent(g, width, height, pin.TextContent ?? "", accentColor, primaryText, secondaryText);
                    }
                }

                Bitmap ret = bmp;
                bmp = null;
                return ret;
            }
            finally
            {
                if (bmp != null)
                {
                    bmp.Dispose();
                }
            }
        }

        private static void RenderColorSwatchContent(
            Graphics g,
            int width,
            int height,
            string swatchColorHex,
            Color borderColor,
            Color primaryText,
            Color secondaryText)
        {
            Color swatchColor;
            string normalizedHex;
            if (!TryParseHexColor(swatchColorHex, out swatchColor, out normalizedHex))
            {
                swatchColor = Color.Black;
                normalizedHex = "#000000";
            }

            string hexLabel = string.Format(
                CultureInfo.InvariantCulture,
                "#{0:X2}{1:X2}{2:X2}",
                swatchColor.R,
                swatchColor.G,
                swatchColor.B);
            string rgbLabel = swatchColor.A < 255
                ? string.Format(CultureInfo.InvariantCulture, "rgba({0}, {1}, {2}, {3})", swatchColor.R, swatchColor.G, swatchColor.B, swatchColor.A)
                : string.Format(CultureInfo.InvariantCulture, "rgb({0}, {1}, {2})", swatchColor.R, swatchColor.G, swatchColor.B);

            int pad = Math.Max(8, Math.Min(16, Math.Min(width, height) / 8));
            int swatchSize = Math.Max(20, Math.Min(height - pad * 2, width / 3));

            Rectangle swatchRect = new Rectangle(pad, (height - swatchSize) / 2, swatchSize, swatchSize);
            using (SolidBrush swatchBrush = new SolidBrush(swatchColor))
            using (Pen swatchBorder = new Pen(borderColor, 1.0f))
            {
                g.FillRectangle(swatchBrush, swatchRect);
                g.DrawRectangle(swatchBorder, swatchRect);
            }

            int textX = swatchRect.Right + pad;
            int textW = Math.Max(16, width - textX - pad);
            float titleSize = Math.Max(11f, Math.Min(20f, height * 0.16f));
            float subSize = Math.Max(10f, Math.Min(15f, height * 0.12f));

            using (Font hexFont = new Font(FontFamily.GenericMonospace, titleSize, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font rgbFont = new Font(FontFamily.GenericSansSerif, subSize, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush primaryBrush = new SolidBrush(primaryText))
            using (SolidBrush secondaryBrush = new SolidBrush(secondaryText))
            using (StringFormat fmt = new StringFormat())
            {
                fmt.Trimming = StringTrimming.EllipsisCharacter;
                fmt.FormatFlags = StringFormatFlags.NoWrap;

                int topY = Math.Max(pad, (height / 2) - (int)titleSize - 2);
                RectangleF hexRect = new RectangleF(textX, topY, textW, titleSize + 8f);
                g.DrawString(hexLabel, hexFont, primaryBrush, hexRect, fmt);

                RectangleF rgbRect = new RectangleF(textX, topY + titleSize + 6f, textW, subSize + 8f);
                g.DrawString(rgbLabel, rgbFont, secondaryBrush, rgbRect, fmt);

                if (swatchColor.A < 255)
                {
                    RectangleF fullHexRect = new RectangleF(textX, topY + titleSize + subSize + 12f, textW, subSize + 6f);
                    g.DrawString(normalizedHex, rgbFont, secondaryBrush, fullHexRect, fmt);
                }
            }
        }

        private static void RenderTextCardContent(
            Graphics g,
            int width,
            int height,
            string textContent,
            Color accentColor,
            Color primaryText,
            Color secondaryText)
        {
            using (SolidBrush accentBrush = new SolidBrush(accentColor))
            {
                g.FillRectangle(accentBrush, 1, 1, 4, height - 2);
            }

            int padX = 14;
            int padY = 10;
            float headerSize = 11f;
            float bodySize = Math.Max(12f, Math.Min(16f, height * 0.11f));

            using (Font headerFont = new Font(FontFamily.GenericSansSerif, headerSize, FontStyle.Bold, GraphicsUnit.Pixel))
            using (Font bodyFont = new Font(FontFamily.GenericSansSerif, bodySize, FontStyle.Regular, GraphicsUnit.Pixel))
            using (SolidBrush headerBrush = new SolidBrush(secondaryText))
            using (SolidBrush bodyBrush = new SolidBrush(primaryText))
            using (StringFormat bodyFmt = new StringFormat())
            {
                g.DrawString("NOTE", headerFont, headerBrush, padX, padY);

                bodyFmt.Trimming = StringTrimming.EllipsisWord;
                float bodyTop = padY + headerSize + 6f;
                RectangleF bodyRect = new RectangleF(
                    padX,
                    bodyTop,
                    Math.Max(16f, width - padX - 10f),
                    Math.Max(16f, height - bodyTop - padY));
                g.DrawString(textContent, bodyFont, bodyBrush, bodyRect, bodyFmt);
            }
        }

        private void DisableAllClickThroughLocked()
        {
            string now = NowUtcString();
            for (int i = 0; i < _pins.Count; i++)
            {
                PinRecord p = _pins[i];
                if (p.ClickThrough)
                {
                    p.ClickThrough = false;
                    p.UpdatedAtUtc = now;
                }
            }
        }

        private PinRecord FindPinByIdLocked(string pinId)
        {
            for (int i = 0; i < _pins.Count; i++)
            {
                if (string.Equals(_pins[i].PinId, pinId, StringComparison.Ordinal))
                {
                    return _pins[i];
                }
            }
            return null;
        }

        private int CountActiveAgentPinsForSessionLocked(string sessionId)
        {
            int count = 0;
            for (int i = 0; i < _pins.Count; i++)
            {
                PinRecord p = _pins[i];
                if (!p.ClosedByUser && !p.ClosedInternal
                    && !p.AdoptedByUser
                    && p.OwnerKind == PinOwnerKind.AgentSession
                    && string.Equals(p.OwnerSessionId, sessionId, StringComparison.Ordinal))
                {
                    count++;
                }
            }
            return count;
        }

        private static bool HasMutationPermissionLocked(
            PinRecord target,
            PinOwnerKind actor,
            string actorSessionId,
            out string code,
            out string error)
        {
            if (actor == PinOwnerKind.User)
            {
                code = ErrorCodes.OK;
                error = null;
                return true;
            }

            if (target.AdoptedByUser || target.OwnerKind != PinOwnerKind.AgentSession)
            {
                code = ErrorCodes.NOT_OWNER;
                error = "Agent session cannot modify or close a user-owned or user-adopted pin.";
                return false;
            }

            if (string.IsNullOrEmpty(actorSessionId)
                || !string.Equals(target.OwnerSessionId, actorSessionId.Trim(), StringComparison.Ordinal))
            {
                code = ErrorCodes.NOT_OWNER;
                error = "Pin belongs to a different session.";
                return false;
            }

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        private static IntRect PreserveAspectRatioBounds(PinRecord target, IntRect requested)
        {
            int refW = target.OriginalWidthPx > 0 ? target.OriginalWidthPx : target.Bounds.Width;
            int refH = target.OriginalHeightPx > 0 ? target.OriginalHeightPx : target.Bounds.Height;
            if (refW <= 0 || refH <= 0)
            {
                return requested;
            }

            double aspect = (double)refW / (double)refH;
            int dw = Math.Abs(requested.Width - target.Bounds.Width);
            int dh = Math.Abs(requested.Height - target.Bounds.Height);

            int adjustedW;
            int adjustedH;
            if (dw >= dh)
            {
                adjustedW = Math.Max(1, requested.Width);
                adjustedH = Math.Max(1, (int)Math.Round(adjustedW / aspect));
            }
            else
            {
                adjustedH = Math.Max(1, requested.Height);
                adjustedW = Math.Max(1, (int)Math.Round(adjustedH * aspect));
            }

            return new IntRect(requested.X, requested.Y, adjustedW, adjustedH);
        }

        private static bool HasSufficientVisibility(IntRect bounds, IntRect[] monitors)
        {
            if (bounds.IsEmpty)
            {
                return false;
            }

            int reqW = Math.Min(MinVisiblePixelsOnMonitor, bounds.Width);
            int reqH = Math.Min(MinVisiblePixelsOnMonitor, bounds.Height);

            for (int i = 0; i < monitors.Length; i++)
            {
                if (monitors[i].IsEmpty)
                {
                    continue;
                }
                IntRect inter = IntRect.Intersect(bounds, monitors[i]);
                if (!inter.IsEmpty && inter.Width >= reqW && inter.Height >= reqH)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryParseHexColor(string raw, out Color color, out string normalizedHex)
        {
            color = Color.Empty;
            normalizedHex = null;
            if (string.IsNullOrEmpty(raw))
            {
                return false;
            }

            string trimmed = raw.Trim();
            if (trimmed.StartsWith("#", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring(1);
            }

            if (trimmed.Length != 6 && trimmed.Length != 8)
            {
                return false;
            }

            uint parsed;
            if (!uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out parsed))
            {
                return false;
            }

            if (trimmed.Length == 6)
            {
                int r = (int)((parsed >> 16) & 0xFF);
                int g = (int)((parsed >> 8) & 0xFF);
                int b = (int)(parsed & 0xFF);
                color = Color.FromArgb(255, r, g, b);
                normalizedHex = "#" + trimmed.ToUpperInvariant();
                return true;
            }
            else
            {
                int a = (int)((parsed >> 24) & 0xFF);
                int r = (int)((parsed >> 16) & 0xFF);
                int g = (int)((parsed >> 8) & 0xFF);
                int b = (int)(parsed & 0xFF);
                color = Color.FromArgb(a, r, g, b);
                normalizedHex = "#" + trimmed.ToUpperInvariant();
                return true;
            }
        }

        private static double ClampDouble(double val, double min, double max)
        {
            if (val < min) return min;
            if (val > max) return max;
            return val;
        }

        private static string NowUtcString()
        {
            return DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        }
    }
}
