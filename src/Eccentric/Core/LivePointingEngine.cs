using System;
using System.Collections.Generic;
using System.Drawing;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public enum PointingVisibilityState
    {
        Inactive = 0,
        Active = 1,
        HiddenStale = 2,
        Ended = 3
    }

    public sealed class TransientPointingMark
    {
        public string MarkId;
        public string Kind; // "callout_box", "arrow", "highlight_box", "pulse_ring"
        public IntRect Bounds; // Frame-local physical pixels inside anchored region
        public string Label;
        public string ColorHex = "#E09FC6";
        public int FrameRevision;
        public DateTime CreatedUtc;
        public DateTime ExpiresUtc;

        public JsonValue ToJson()
        {
            JsonValue o = JsonValue.Object();
            o.Set("markId", JsonValue.FromString(MarkId ?? ""));
            o.Set("kind", JsonValue.FromString(Kind ?? "callout_box"));
            o.Set("bounds", LivePointingEngine.RectToJson(Bounds));
            o.Set("label", JsonValue.FromString(Label ?? ""));
            o.Set("color", JsonValue.FromString(ColorHex ?? "#E09FC6"));
            o.Set("frameRevision", JsonValue.FromInt(FrameRevision));
            o.Set("expiresUtc", JsonValue.FromString(ExpiresUtc.ToString("o")));
            return o;
        }
    }

    public sealed class LivePointingSession
    {
        public string PointingSessionId;
        public string CompanionSessionId;
        public PointingVisibilityState State;
        public IntRect AnchoredScreenBounds;
        public long AnchoredTargetWindowHandle;
        public IntRect[] AnchoredTopology;
        public int FrameRevision;
        public bool ClickThrough;
        public string StaleReason;
        public DateTime CreatedUtc;
        public DateTime ExpiresUtc;
        public readonly List<TransientPointingMark> Marks = new List<TransientPointingMark>();

        public JsonValue ToJson()
        {
            JsonValue o = JsonValue.Object();
            o.Set("pointingSessionId", JsonValue.FromString(PointingSessionId ?? ""));
            o.Set("state", JsonValue.FromString(State.ToString()));
            o.Set("anchoredScreenBounds", LivePointingEngine.RectToJson(AnchoredScreenBounds));
            o.Set("frameRevision", JsonValue.FromInt(FrameRevision));
            o.Set("clickThrough", JsonValue.FromBool(ClickThrough));
            o.Set("staleReason", StaleReason != null ? JsonValue.FromString(StaleReason) : JsonValue.Null());
            o.Set("expiresUtc", JsonValue.FromString(ExpiresUtc.ToString("o")));
            JsonValue arr = JsonValue.Array();
            for (int i = 0; i < Marks.Count; i++) arr.ArrayValue.Add(Marks[i].ToJson());
            o.Set("marks", arr);
            return o;
        }
    }

    /// <summary>
    /// Scoped, transient live desktop pointing engine (P3-06, R-38).
    /// Strict safety invariants:
    ///   - User explicitly selects the visible shared window/region and initiates each session.
    ///   - Marks are short-lived (max 60 s, default 15 s) and anchored strictly to a verified FrameRevision.
    ///   - Any focus change, geometry move/resize, monitor topology change, or expiry IMMEDIATELY hides all
    ///     marks (HiddenStale) and rejects subsequent marks with STALE_FRAME until explicit user refresh.
    ///   - Refresh clears all prior marks (never blindly carries coordinates onto a new page!).
    ///   - Click-through is allowed ONLY when RecoveryRouteAvailable == true; losing recovery route
    ///     immediately disables click-through and hides marks.
    ///   - Zero passive monitoring, zero mouse/keyboard injection, zero network.
    /// </summary>
    public sealed class LivePointingEngine
    {
        public const int DefaultSessionMinutes = 10;
        public const int MaxSessionMinutes = 30;
        public const int DefaultMarkTtlSeconds = 15;
        public const int MaxMarkTtlSeconds = 60;
        public const int MaxActiveMarks = 16;

        private readonly object _sync = new object();
        private LivePointingSession _active;
        private bool _recoveryRouteAvailable = true;

        public bool RecoveryRouteAvailable
        {
            get { lock (_sync) return _recoveryRouteAvailable; }
        }

        public void SetRecoveryRouteAvailable(bool available)
        {
            lock (_sync)
            {
                _recoveryRouteAvailable = available;
                if (!available && _active != null && _active.State == PointingVisibilityState.Active)
                {
                    _active.ClickThrough = false;
                    _active.State = PointingVisibilityState.HiddenStale;
                    _active.StaleReason = "Click-through recovery route lost; overlay hidden safely.";
                    _active.Marks.Clear();
                }
            }
        }

        public bool StartUserSession(
            string companionSessionId,
            IntRect selectedScreenBounds,
            long targetWindowHandle,
            IntRect[] currentTopology,
            bool wantClickThrough,
            int durationMinutes,
            DateTime nowUtc,
            out LivePointingSession session,
            out string code,
            out string error)
        {
            lock (_sync)
            {
                session = null;
                if (selectedScreenBounds.IsEmpty || selectedScreenBounds.Width < 16 || selectedScreenBounds.Height < 16)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Pointing session requires a valid user-selected visible region (>= 16x16 px).";
                    return false;
                }
                if (wantClickThrough && !_recoveryRouteAvailable)
                {
                    code = ErrorCodes.UNSUPPORTED_FEATURE;
                    error = "Click-through pointing cannot be enabled without a tested independent recovery route.";
                    return false;
                }

                int mins = durationMinutes > 0 ? Math.Min(MaxSessionMinutes, durationMinutes) : DefaultSessionMinutes;
                LivePointingSession s = new LivePointingSession();
                s.PointingSessionId = "pt_" + Guid.NewGuid().ToString("N").Substring(0, 12);
                s.CompanionSessionId = companionSessionId;
                s.State = PointingVisibilityState.Active;
                s.AnchoredScreenBounds = selectedScreenBounds;
                s.AnchoredTargetWindowHandle = targetWindowHandle;
                s.AnchoredTopology = CloneTopology(currentTopology);
                s.FrameRevision = 1;
                s.ClickThrough = wantClickThrough;
                s.StaleReason = null;
                s.CreatedUtc = nowUtc;
                s.ExpiresUtc = nowUtc.AddMinutes(mins);

                _active = s;
                session = CloneSession(s);
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool AddTransientMark(
            string pointingSessionId,
            int expectedFrameRevision,
            string kind,
            IntRect frameLocalBounds,
            string label,
            string colorHex,
            int ttlSeconds,
            DateTime nowUtc,
            out TransientPointingMark mark,
            out string code,
            out string error)
        {
            lock (_sync)
            {
                mark = null;
                if (_active == null || _active.PointingSessionId != pointingSessionId)
                {
                    code = ErrorCodes.SESSION_EXPIRED;
                    error = "No matching active pointing session.";
                    return false;
                }

                PruneAndCheckExpiryLocked(nowUtc);
                if (_active.State == PointingVisibilityState.Ended)
                {
                    code = ErrorCodes.SESSION_EXPIRED;
                    error = "Pointing session has ended or expired.";
                    return false;
                }
                if (_active.State == PointingVisibilityState.HiddenStale)
                {
                    code = ErrorCodes.REVISION_CONFLICT;
                    error = "STALE_FRAME: Pointing overlay is hidden (" + (_active.StaleReason ?? "frame changed") + "). User-triggered refresh required.";
                    return false;
                }
                if (expectedFrameRevision != _active.FrameRevision)
                {
                    code = ErrorCodes.REVISION_CONFLICT;
                    error = "STALE_FRAME: Expected frameRevision " + expectedFrameRevision + " does not match active frameRevision " + _active.FrameRevision + ".";
                    return false;
                }

                IntRect frameDomain = new IntRect(0, 0, _active.AnchoredScreenBounds.Width, _active.AnchoredScreenBounds.Height);
                if (frameLocalBounds.IsEmpty || !frameDomain.ContainsRect(frameLocalBounds))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Pointing mark coordinates must lie strictly inside anchored frame bounds " + frameDomain.Width + "x" + frameDomain.Height + ".";
                    return false;
                }
                if (_active.Marks.Count >= MaxActiveMarks)
                {
                    code = ErrorCodes.LIMIT_EXCEEDED;
                    error = "Maximum concurrent transient pointing marks (" + MaxActiveMarks + ") reached.";
                    return false;
                }

                string normKind = string.IsNullOrEmpty(kind) ? "callout_box" : kind.Trim().ToLowerInvariant();
                if (normKind != "callout_box" && normKind != "arrow" && normKind != "highlight_box" && normKind != "pulse_ring")
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Unsupported pointing mark kind '" + kind + "'.";
                    return false;
                }

                int ttl = ttlSeconds > 0 ? Math.Min(MaxMarkTtlSeconds, ttlSeconds) : DefaultMarkTtlSeconds;
                TransientPointingMark m = new TransientPointingMark();
                m.MarkId = "pm_" + Guid.NewGuid().ToString("N").Substring(0, 10);
                m.Kind = normKind;
                m.Bounds = frameLocalBounds;
                m.Label = label != null && label.Length > 120 ? label.Substring(0, 120) : (label ?? "");
                m.ColorHex = string.IsNullOrEmpty(colorHex) ? "#E09FC6" : colorHex;
                m.FrameRevision = _active.FrameRevision;
                m.CreatedUtc = nowUtc;
                m.ExpiresUtc = nowUtc.AddSeconds(ttl);
                _active.Marks.Add(m);

                mark = m;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        /// <summary>
        /// Evaluates live desktop state; immediately hides all marks if focus, geometry, topology, or TTL changed (R-38).
        /// </summary>
        public LivePointingSession EvaluateEnvironment(
            long currentForegroundHandle,
            IntRect currentTargetBounds,
            IntRect[] currentTopology,
            DateTime nowUtc)
        {
            lock (_sync)
            {
                if (_active == null) return null;
                PruneAndCheckExpiryLocked(nowUtc);
                if (_active.State != PointingVisibilityState.Active) return CloneSession(_active);

                if (_active.AnchoredTargetWindowHandle != 0 && currentForegroundHandle != 0 &&
                    currentForegroundHandle != _active.AnchoredTargetWindowHandle)
                {
                    HideAsStaleLocked("Active foreground window changed; transient marks hidden.");
                }
                else if (!currentTargetBounds.IsEmpty && currentTargetBounds != _active.AnchoredScreenBounds)
                {
                    HideAsStaleLocked("Target window/region moved or resized; transient marks hidden.");
                }
                else if (_active.AnchoredTopology != null && currentTopology != null &&
                         !TopologiesEqual(_active.AnchoredTopology, currentTopology))
                {
                    HideAsStaleLocked("Monitor topology changed; transient marks hidden.");
                }

                return CloneSession(_active);
            }
        }

        public static JsonValue RectToJson(IntRect r)
        {
            JsonValue o = JsonValue.Object();
            o.Set("x", JsonValue.FromInt(r.X));
            o.Set("y", JsonValue.FromInt(r.Y));
            o.Set("width", JsonValue.FromInt(r.Width));
            o.Set("height", JsonValue.FromInt(r.Height));
            return o;
        }

        private static bool TopologiesEqual(IntRect[] a, IntRect[] b)
        {
            if (a == null && b == null) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }
            return true;
        }

        /// <summary>
        /// User-triggered refresh re-anchors to current verified bounds, increments FrameRevision, and clears ALL prior marks!
        /// </summary>
        public bool RefreshByUser(
            string pointingSessionId,
            IntRect newVerifiedBounds,
            long newTargetHandle,
            IntRect[] newTopology,
            DateTime nowUtc,
            out LivePointingSession updated,
            out string code,
            out string error)
        {
            lock (_sync)
            {
                updated = null;
                if (_active == null || _active.PointingSessionId != pointingSessionId || _active.State == PointingVisibilityState.Ended)
                {
                    code = ErrorCodes.SESSION_EXPIRED;
                    error = "Pointing session not active.";
                    return false;
                }
                if (nowUtc >= _active.ExpiresUtc)
                {
                    _active.State = PointingVisibilityState.Ended;
                    _active.Marks.Clear();
                    code = ErrorCodes.SESSION_EXPIRED;
                    error = "Pointing session expired.";
                    return false;
                }
                if (newVerifiedBounds.IsEmpty || newVerifiedBounds.Width < 16 || newVerifiedBounds.Height < 16)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Refresh bounds must be valid visible pixels.";
                    return false;
                }

                // Never carry old marks onto a refreshed page/frame!
                _active.Marks.Clear();
                _active.AnchoredScreenBounds = newVerifiedBounds;
                if (newTargetHandle != 0) _active.AnchoredTargetWindowHandle = newTargetHandle;
                _active.AnchoredTopology = CloneTopology(newTopology);
                _active.FrameRevision++;
                _active.State = PointingVisibilityState.Active;
                _active.StaleReason = null;

                updated = CloneSession(_active);
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public bool EndSession(string pointingSessionId, out string code, out string error)
        {
            lock (_sync)
            {
                if (_active == null || (!string.IsNullOrEmpty(pointingSessionId) && _active.PointingSessionId != pointingSessionId))
                {
                    code = ErrorCodes.SESSION_EXPIRED;
                    error = "No matching pointing session.";
                    return false;
                }
                _active.Marks.Clear();
                _active.ClickThrough = false;
                _active.State = PointingVisibilityState.Ended;
                _active.StaleReason = "Ended by user/session.";
                code = ErrorCodes.OK;
                error = null;
                return true;
            }
        }

        public LivePointingSession GetSnapshot(DateTime nowUtc)
        {
            lock (_sync)
            {
                if (_active == null) return null;
                PruneAndCheckExpiryLocked(nowUtc);
                return CloneSession(_active);
            }
        }

        private void HideAsStaleLocked(string reason)
        {
            _active.State = PointingVisibilityState.HiddenStale;
            _active.StaleReason = reason;
            _active.Marks.Clear();
        }

        private void PruneAndCheckExpiryLocked(DateTime nowUtc)
        {
            if (_active == null || _active.State == PointingVisibilityState.Ended) return;
            if (nowUtc >= _active.ExpiresUtc)
            {
                _active.State = PointingVisibilityState.Ended;
                _active.ClickThrough = false;
                _active.StaleReason = "Session expired.";
                _active.Marks.Clear();
                return;
            }
            for (int i = _active.Marks.Count - 1; i >= 0; i--)
            {
                if (nowUtc >= _active.Marks[i].ExpiresUtc) _active.Marks.RemoveAt(i);
            }
        }

        private static IntRect[] CloneTopology(IntRect[] topo)
        {
            if (topo == null) return null;
            IntRect[] copy = new IntRect[topo.Length];
            Array.Copy(topo, copy, topo.Length);
            return copy;
        }

        private static LivePointingSession CloneSession(LivePointingSession s)
        {
            LivePointingSession c = new LivePointingSession();
            c.PointingSessionId = s.PointingSessionId;
            c.CompanionSessionId = s.CompanionSessionId;
            c.State = s.State;
            c.AnchoredScreenBounds = s.AnchoredScreenBounds;
            c.AnchoredTargetWindowHandle = s.AnchoredTargetWindowHandle;
            c.AnchoredTopology = CloneTopology(s.AnchoredTopology);
            c.FrameRevision = s.FrameRevision;
            c.ClickThrough = s.ClickThrough;
            c.StaleReason = s.StaleReason;
            c.CreatedUtc = s.CreatedUtc;
            c.ExpiresUtc = s.ExpiresUtc;
            for (int i = 0; i < s.Marks.Count; i++) c.Marks.Add(s.Marks[i]);
            return c;
        }
    }
}
