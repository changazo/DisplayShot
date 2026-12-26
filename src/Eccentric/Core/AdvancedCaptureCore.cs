using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public enum BoundaryDetectionMode
    {
        Off = 0,
        WindowOnly = 1,
        ControlAware = 2
    }

    public sealed class WindowBoundaryNode
    {
        private long _area;

        public WindowBoundaryNode()
        {
            Handle = 0L;
            RootHandle = 0L;
            Bounds = IntRect.Empty;
            IsTopLevel = false;
            Depth = 0;
            _area = 0L;
        }

        public WindowBoundaryNode(long handle, IntRect bounds, bool isTopLevel, int depth)
            : this(handle, isTopLevel ? handle : 0L, bounds, isTopLevel, depth, bounds.Area)
        {
        }

        public WindowBoundaryNode(long handle, long rootHandle, IntRect bounds, bool isTopLevel, int depth, long area)
        {
            Handle = handle;
            RootHandle = rootHandle;
            Bounds = bounds;
            IsTopLevel = isTopLevel;
            Depth = depth < 0 ? 0 : depth;
            _area = area > 0 ? area : bounds.Area;
        }

        // Geometry and hierarchy ONLY — zero window title/text scraping.
        public long Handle { get; set; }
        public long RootHandle { get; set; }
        public IntRect Bounds { get; set; }
        public bool IsTopLevel { get; set; }
        public int Depth { get; set; }

        public long Area
        {
            get { return _area > 0 ? _area : Bounds.Area; }
            set { _area = value; }
        }

        public WindowBoundaryNode Clone()
        {
            return new WindowBoundaryNode(Handle, RootHandle, Bounds, IsTopLevel, Depth, Area);
        }
    }

    public sealed class WindowBoundaryCycler
    {
        public const int MaxNodesPerPoint = 32;
        public const int MaxHierarchyDepth = 16;

        private readonly List<WindowBoundaryNode> _candidates = new List<WindowBoundaryNode>();
        private int _currentIndex = -1;
        private BoundaryDetectionMode _mode = BoundaryDetectionMode.ControlAware;

        public int Count
        {
            get { return _candidates.Count; }
        }

        public int CurrentIndex
        {
            get { return _currentIndex; }
        }

        public bool HasCandidates
        {
            get { return _candidates.Count > 0 && _currentIndex >= 0 && _currentIndex < _candidates.Count; }
        }

        public BoundaryDetectionMode Mode
        {
            get { return _mode; }
        }

        public WindowBoundaryNode CurrentNode
        {
            get { return HasCandidates ? _candidates[_currentIndex] : null; }
        }

        public IntRect CurrentRect
        {
            get { return HasCandidates ? _candidates[_currentIndex].Bounds : IntRect.Empty; }
        }

        public IList<WindowBoundaryNode> Candidates
        {
            get { return new List<WindowBoundaryNode>(_candidates).AsReadOnly(); }
        }

        public void Reset()
        {
            _candidates.Clear();
            _currentIndex = -1;
        }

        public List<WindowBoundaryNode> FindCandidatesAtPoint(
            IList<WindowBoundaryNode> nodes,
            int screenX,
            int screenY,
            BoundaryDetectionMode mode)
        {
            _candidates.Clear();
            _currentIndex = -1;
            _mode = mode;

            if (mode == BoundaryDetectionMode.Off || nodes == null || nodes.Count == 0)
            {
                return new List<WindowBoundaryNode>();
            }

            if (mode == BoundaryDetectionMode.WindowOnly)
            {
                HashSet<IntRect> seenBounds = new HashSet<IntRect>();
                for (int i = 0; i < nodes.Count && _candidates.Count < MaxNodesPerPoint; i++)
                {
                    WindowBoundaryNode n = nodes[i];
                    if (n == null || !n.IsTopLevel || n.Bounds.IsEmpty)
                    {
                        continue;
                    }
                    if (!n.Bounds.Contains(screenX, screenY))
                    {
                        continue;
                    }
                    if (!seenBounds.Add(n.Bounds))
                    {
                        continue;
                    }
                    _candidates.Add(n.Clone());
                }

                if (_candidates.Count > 0)
                {
                    _currentIndex = 0;
                }
                return new List<WindowBoundaryNode>(_candidates);
            }

            // BoundaryDetectionMode.ControlAware
            WindowBoundaryNode topWindow = null;
            for (int i = 0; i < nodes.Count; i++)
            {
                WindowBoundaryNode n = nodes[i];
                if (n != null && n.IsTopLevel && !n.Bounds.IsEmpty && n.Bounds.Contains(screenX, screenY))
                {
                    topWindow = n;
                    break;
                }
            }

            List<IndexedBoundary> collected = new List<IndexedBoundary>();
            WindowBoundaryNode currentPrecedingTop = null;
            for (int i = 0; i < nodes.Count; i++)
            {
                WindowBoundaryNode n = nodes[i];
                if (n == null || n.Bounds.IsEmpty)
                {
                    continue;
                }
                if (n.IsTopLevel)
                {
                    currentPrecedingTop = n;
                    if (topWindow != null && ReferenceEquals(n, topWindow))
                    {
                        collected.Add(new IndexedBoundary(i, n.Clone()));
                    }
                    continue;
                }

                if (n.Depth > MaxHierarchyDepth)
                {
                    continue;
                }
                if (!n.Bounds.Contains(screenX, screenY))
                {
                    continue;
                }

                if (topWindow != null)
                {
                    if (n.RootHandle != 0L)
                    {
                        if (n.RootHandle != topWindow.Handle)
                        {
                            continue;
                        }
                    }
                    else if (currentPrecedingTop != null)
                    {
                        if (!ReferenceEquals(currentPrecedingTop, topWindow) && currentPrecedingTop.Handle != topWindow.Handle)
                        {
                            continue;
                        }
                    }
                    else if (!topWindow.Bounds.ContainsRect(n.Bounds))
                    {
                        continue;
                    }
                }

                collected.Add(new IndexedBoundary(i, n.Clone()));
            }

            collected.Sort(delegate(IndexedBoundary a, IndexedBoundary b)
            {
                int cmp = a.Node.Area.CompareTo(b.Node.Area);
                if (cmp != 0) return cmp;
                cmp = b.Node.Depth.CompareTo(a.Node.Depth);
                if (cmp != 0) return cmp;
                cmp = a.Node.IsTopLevel.CompareTo(b.Node.IsTopLevel);
                if (cmp != 0) return cmp;
                return a.Index.CompareTo(b.Index);
            });

            HashSet<IntRect> seenRects = new HashSet<IntRect>();
            for (int i = 0; i < collected.Count && _candidates.Count < MaxNodesPerPoint; i++)
            {
                WindowBoundaryNode candidate = collected[i].Node;
                if (seenRects.Add(candidate.Bounds))
                {
                    _candidates.Add(candidate);
                }
            }

            if (_candidates.Count > 0)
            {
                _currentIndex = 0;
            }
            return new List<WindowBoundaryNode>(_candidates);
        }

        public IntRect CycleNext()
        {
            if (_candidates.Count == 0)
            {
                _currentIndex = -1;
                return IntRect.Empty;
            }
            _currentIndex = (_currentIndex + 1) % _candidates.Count;
            return _candidates[_currentIndex].Bounds;
        }

        public IntRect CyclePrev()
        {
            if (_candidates.Count == 0)
            {
                _currentIndex = -1;
                return IntRect.Empty;
            }
            _currentIndex = (_currentIndex - 1 + _candidates.Count) % _candidates.Count;
            return _candidates[_currentIndex].Bounds;
        }

        public static List<WindowBoundaryNode> EnumerateWin32Boundaries(IntRect virtualDesktop)
        {
            List<WindowBoundaryNode> result = new List<WindowBoundaryNode>();
            if (!IsWindowsPlatform())
            {
                return result;
            }

            const int MaxTopLevelWindows = 256;
            const int MaxChildrenPerWindow = 128;

            try
            {
                List<IntPtr> topHandles = new List<IntPtr>();
                EnumWindowsProc callback = delegate(IntPtr hwnd, IntPtr lParam)
                {
                    if (topHandles.Count >= MaxTopLevelWindows)
                    {
                        return false;
                    }
                    if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd))
                    {
                        return true;
                    }
                    if (IsWindowCloaked(hwnd))
                    {
                        return true;
                    }
                    topHandles.Add(hwnd);
                    return true;
                };

                EnumWindows(callback, IntPtr.Zero);
                GC.KeepAlive(callback);

                for (int i = 0; i < topHandles.Count; i++)
                {
                    IntPtr topHwnd = topHandles[i];
                    IntRect topBounds;
                    if (!TryGetWindowBounds(topHwnd, out topBounds))
                    {
                        continue;
                    }
                    if (!virtualDesktop.IsEmpty)
                    {
                        topBounds = IntRect.Intersect(topBounds, virtualDesktop);
                    }
                    if (topBounds.IsEmpty)
                    {
                        continue;
                    }

                    long topId = topHwnd.ToInt64();
                    result.Add(new WindowBoundaryNode(topId, topId, topBounds, true, 0, topBounds.Area));

                    int childrenAdded = 0;
                    EnumChildTree(topHwnd, topId, topBounds, 1, ref childrenAdded, MaxChildrenPerWindow, result);
                }
            }
            catch (DllNotFoundException)
            {
                return new List<WindowBoundaryNode>();
            }
            catch (EntryPointNotFoundException)
            {
                return new List<WindowBoundaryNode>();
            }
            catch (Exception)
            {
                return new List<WindowBoundaryNode>();
            }

            return result;
        }

        private static void EnumChildTree(
            IntPtr parentHwnd,
            long rootHandle,
            IntRect rootBounds,
            int depth,
            ref int childrenAdded,
            int maxChildren,
            List<WindowBoundaryNode> output)
        {
            if (depth > MaxHierarchyDepth || childrenAdded >= maxChildren)
            {
                return;
            }

            IntPtr child = GetWindow(parentHwnd, GW_CHILD);
            int guard = 0;
            while (child != IntPtr.Zero && childrenAdded < maxChildren && guard < 512)
            {
                guard++;
                if (IsWindowVisible(child))
                {
                    RECT r;
                    if (GetWindowRect(child, out r))
                    {
                        IntRect childBounds = IntRect.FromLtrb(r.Left, r.Top, r.Right, r.Bottom);
                        IntRect clipped = IntRect.Intersect(childBounds, rootBounds);
                        if (!clipped.IsEmpty)
                        {
                            output.Add(new WindowBoundaryNode(child.ToInt64(), rootHandle, clipped, false, depth, clipped.Area));
                            childrenAdded++;
                            if (depth < MaxHierarchyDepth && childrenAdded < maxChildren)
                            {
                                EnumChildTree(child, rootHandle, clipped, depth + 1, ref childrenAdded, maxChildren, output);
                            }
                        }
                    }
                }
                child = GetWindow(child, GW_HWNDNEXT);
            }
        }

        private static bool IsWindowCloaked(IntPtr hwnd)
        {
            try
            {
                int cloaked = 0;
                int hr = DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out cloaked, sizeof(int));
                return hr == 0 && cloaked != 0;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static bool TryGetWindowBounds(IntPtr hwnd, out IntRect bounds)
        {
            bounds = IntRect.Empty;
            try
            {
                RECT dwmRect;
                int hr = DwmGetWindowAttributeRect(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out dwmRect, Marshal.SizeOf(typeof(RECT)));
                if (hr == 0)
                {
                    bounds = IntRect.FromLtrb(dwmRect.Left, dwmRect.Top, dwmRect.Right, dwmRect.Bottom);
                    if (!bounds.IsEmpty)
                    {
                        return true;
                    }
                }
            }
            catch (Exception)
            {
            }

            try
            {
                RECT winRect;
                if (GetWindowRect(hwnd, out winRect))
                {
                    bounds = IntRect.FromLtrb(winRect.Left, winRect.Top, winRect.Right, winRect.Bottom);
                    return !bounds.IsEmpty;
                }
            }
            catch (Exception)
            {
            }

            return false;
        }

        internal static bool IsWindowsPlatform()
        {
            PlatformID platform = Environment.OSVersion.Platform;
            return platform == PlatformID.Win32NT
                || platform == PlatformID.Win32Windows
                || platform == PlatformID.Win32S
                || platform == PlatformID.WinCE;
        }

        private sealed class IndexedBoundary
        {
            public readonly int Index;
            public readonly WindowBoundaryNode Node;

            public IndexedBoundary(int index, WindowBoundaryNode node)
            {
                Index = index;
                Node = node;
            }
        }

        private const int GW_HWNDNEXT = 2;
        private const int GW_CHILD = 5;
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const int DWMWA_CLOAKED = 14;

        private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, int uCmd);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")]
        private static extern int DwmGetWindowAttributeRect(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);
    }

    public sealed class WindowIsolationCapability
    {
        public WindowIsolationCapability()
        {
            WgcAvailable = false;
            WgcReason = "";
            TransparentMarginSupported = false;
            OsVersionString = "";
        }

        public bool WgcAvailable { get; set; }
        public string WgcReason { get; set; }
        public bool TransparentMarginSupported { get; set; }
        public string OsVersionString { get; set; }
    }

    public sealed class IsolatedCaptureResult : IDisposable
    {
        public IsolatedCaptureResult()
        {
            Ok = false;
            Code = ErrorCodes.INTERNAL_ERROR;
            Subcode = null;
            Message = "";
            Image = null;
            TrulyIsolated = false;
            TransparentMarginApplied = false;
            MarginPx = 0;
            Transform = null;
        }

        public bool Ok { get; set; }
        public string Code { get; set; }
        public string Subcode { get; set; }
        public string Message { get; set; }
        public Bitmap Image { get; set; }
        public bool TrulyIsolated { get; set; }
        public bool TransparentMarginApplied { get; set; }
        public int MarginPx { get; set; }
        public SourceToOutputTransform Transform { get; set; }

        public static IsolatedCaptureResult Failure(string code, string subcode, string message)
        {
            IsolatedCaptureResult res = new IsolatedCaptureResult();
            res.Ok = false;
            res.Code = string.IsNullOrEmpty(code) ? ErrorCodes.INTERNAL_ERROR : code;
            res.Subcode = string.IsNullOrEmpty(subcode) ? null : subcode;
            res.Message = message ?? "";
            res.TrulyIsolated = false;
            res.TransparentMarginApplied = false;
            res.MarginPx = 0;
            res.Transform = null;
            return res;
        }

        public void Dispose()
        {
            Bitmap img = Image;
            Image = null;
            if (img != null)
            {
                try
                {
                    img.Dispose();
                }
                catch (Exception)
                {
                }
            }
        }
    }

    public static class IsolatedWindowCapture
    {
        public const int MaxMarginPx = 256;
        public const int MaxShadowBlurPx = 64;
        private const int MinWgcWindowsBuild = 18362;

        public static WindowIsolationCapability ProbeCapability()
        {
            WindowIsolationCapability cap = new WindowIsolationCapability();
            cap.OsVersionString = Environment.OSVersion.VersionString;
            cap.TransparentMarginSupported = ProbeGdiPlusAlphaSupport();

            if (!WindowBoundaryCycler.IsWindowsPlatform())
            {
                cap.WgcAvailable = false;
                cap.WgcReason = "Windows.Graphics.Capture is unavailable on non-Windows platform '" + Environment.OSVersion.Platform.ToString() + "'.";
                return cap;
            }

            int major;
            int minor;
            int build;
            GetTrueWindowsVersion(out major, out minor, out build);
            cap.OsVersionString = string.Format(CultureInfo.InvariantCulture, "Windows {0}.{1}.{2}", major, minor, build);

            if (major < 10 || (major == 10 && build < MinWgcWindowsBuild))
            {
                cap.WgcAvailable = false;
                cap.WgcReason = string.Format(
                    CultureInfo.InvariantCulture,
                    "Windows.Graphics.Capture requires Windows 10 build {0}+ (detected {1}.{2}.{3}).",
                    MinWgcWindowsBuild,
                    major,
                    minor,
                    build);
                return cap;
            }

            string probeReason;
            bool runtimeOk = ProbeWgcActivationFactory(out probeReason);
            cap.WgcAvailable = runtimeOk;
            cap.WgcReason = probeReason;
            return cap;
        }

        public static bool ValidateTargetWindow(
            bool isVisible,
            bool isMinimized,
            bool isCloaked,
            bool isProtectedDisplayAffinity,
            IntRect windowRect,
            out string code,
            out string subcode,
            out string error)
        {
            if (isProtectedDisplayAffinity)
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                subcode = ErrorCodes.PROTECTED_UNAVAILABLE;
                error = "Target window has protected display affinity (WDA_EXCLUDEFROMCAPTURE / WDA_MONITOR) and cannot be captured.";
                return false;
            }

            if (isMinimized)
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                subcode = ErrorCodes.PROTECTED_UNAVAILABLE;
                error = "Target window is minimized and cannot be captured cleanly without unminimizing.";
                return false;
            }

            if (isCloaked)
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                subcode = ErrorCodes.PROTECTED_UNAVAILABLE;
                error = "Target window is cloaked/hidden by the shell and cannot be captured.";
                return false;
            }

            if (!isVisible)
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                subcode = ErrorCodes.PROTECTED_UNAVAILABLE;
                error = "Target window is not visible.";
                return false;
            }

            if (windowRect.IsEmpty)
            {
                code = ErrorCodes.UNSUPPORTED_FEATURE;
                subcode = ErrorCodes.PROTECTED_UNAVAILABLE;
                error = "Target window bounds are empty.";
                return false;
            }

            code = ErrorCodes.OK;
            subcode = null;
            error = null;
            return true;
        }

        /// <summary>
        /// Attempts genuine Windows.Graphics.Capture isolated window capture (CAP-07), optionally applying
        /// transparent margin and drop shadow. Preserves TrulyIsolated = true ONLY when WGC capture succeeded.
        /// </summary>
        public static IsolatedCaptureResult TryCaptureWindowIsolated(
            IntPtr hwnd,
            int marginPx,
            bool addShadow,
            int shadowBlurPx,
            double shadowOpacity,
            int timeoutMs)
        {
            IsolatedCaptureResult raw = WindowsGraphicsCaptureInterop.TryCaptureWindowSingleFrame(hwnd, timeoutMs);
            if (!raw.Ok || raw.Image == null) return raw;
            if (marginPx <= 0 && !addShadow) return raw;

            using (raw)
            {
                SourceToOutputTransform xf;
                IsolatedCaptureResult framed = ApplyTransparentMarginAndShadow(raw.Image, marginPx, addShadow, shadowBlurPx, shadowOpacity, out xf);
                if (framed.Ok)
                {
                    framed.TrulyIsolated = true;
                    framed.Message = "Captured truly isolated window via Windows.Graphics.Capture with transparent framing.";
                }
                return framed;
            }
        }

        public static IsolatedCaptureResult ApplyTransparentMarginAndShadow(
            Bitmap windowContent,
            int marginPx,
            bool addShadow,
            int shadowBlurPx,
            double shadowOpacity,
            out SourceToOutputTransform transform)
        {
            transform = null;
            if (windowContent == null)
            {
                return IsolatedCaptureResult.Failure(
                    ErrorCodes.INVALID_ARGUMENT,
                    null,
                    "Window content bitmap cannot be null.");
            }

            int srcW = windowContent.Width;
            int srcH = windowContent.Height;
            if (srcW <= 0 || srcH <= 0)
            {
                return IsolatedCaptureResult.Failure(
                    ErrorCodes.INVALID_ARGUMENT,
                    null,
                    "Window content bitmap dimensions must be positive.");
            }

            int effectiveMargin = marginPx < 0 ? 0 : (marginPx > MaxMarginPx ? MaxMarginPx : marginPx);
            int effectiveBlur = shadowBlurPx < 0 ? 0 : (shadowBlurPx > MaxShadowBlurPx ? MaxShadowBlurPx : shadowBlurPx);
            double effectiveOpacity = (double.IsNaN(shadowOpacity) || double.IsInfinity(shadowOpacity))
                ? 0.0
                : Math.Max(0.0, Math.Min(1.0, shadowOpacity));

            int outW;
            int outH;
            try
            {
                checked
                {
                    outW = srcW + effectiveMargin * 2;
                    outH = srcH + effectiveMargin * 2;
                }
            }
            catch (OverflowException)
            {
                return IsolatedCaptureResult.Failure(
                    ErrorCodes.LIMIT_EXCEEDED,
                    null,
                    "Output bitmap dimensions overflowed 32-bit integer.");
            }

            long pixels;
            long bytes;
            string budgetErr;
            if (!GeometryMath.TryComputePixelBytes(
                outW,
                outH,
                4,
                ResourceBudgets.MaxDecodedPixels,
                ResourceBudgets.MaxDecodedBytes,
                out pixels,
                out bytes,
                out budgetErr))
            {
                return IsolatedCaptureResult.Failure(ErrorCodes.LIMIT_EXCEEDED, null, budgetErr);
            }

            Bitmap output = new Bitmap(outW, outH, PixelFormat.Format32bppArgb);
            try
            {
                using (Graphics g = Graphics.FromImage(output))
                {
                    g.Clear(Color.Transparent);

                    bool drawShadow = addShadow && effectiveMargin >= 2 && effectiveBlur > 0 && effectiveOpacity > 0.0;
                    if (drawShadow)
                    {
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.CompositingMode = CompositingMode.SourceOver;

                        int maxSpread = effectiveMargin - 1;
                        int spread = Math.Min(maxSpread, effectiveBlur);
                        int yOffset = Math.Min(Math.Max(0, maxSpread - spread), Math.Max(1, spread / 4));
                        int layers = Math.Max(1, Math.Min(16, spread));

                        for (int i = layers; i >= 1; i--)
                        {
                            double t = (double)i / (double)layers;
                            int pad = Math.Max(1, (int)Math.Round(spread * t));
                            if (pad >= effectiveMargin)
                            {
                                pad = effectiveMargin - 1;
                            }
                            double falloff = (1.0 - t) * (1.0 - t) * 0.45 + 0.05;
                            int alpha = (int)Math.Round(255.0 * effectiveOpacity * falloff / layers * 2.2);
                            if (alpha <= 0) continue;
                            if (alpha > 200) alpha = 200;

                            int sx = effectiveMargin - pad;
                            int sy = effectiveMargin - pad + yOffset;
                            int sw = srcW + pad * 2;
                            int sh = srcH + pad * 2;

                            // Clamp strictly inside outer 1px transparent border
                            if (sx < 1) sx = 1;
                            if (sy < 1) sy = 1;
                            if (sx + sw > outW - 1) sw = (outW - 1) - sx;
                            if (sy + sh > outH - 1) sh = (outH - 1) - sy;
                            if (sw <= 0 || sh <= 0) continue;

                            using (SolidBrush shadowBrush = new SolidBrush(Color.FromArgb(alpha, 0, 0, 0)))
                            {
                                g.FillRectangle(shadowBrush, sx, sy, sw, sh);
                            }
                        }
                    }

                    g.CompositingMode = drawShadow ? CompositingMode.SourceOver : CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(
                        windowContent,
                        new Rectangle(effectiveMargin, effectiveMargin, srcW, srcH),
                        0,
                        0,
                        srcW,
                        srcH,
                        GraphicsUnit.Pixel);
                }
            }
            catch (Exception ex)
            {
                output.Dispose();
                return IsolatedCaptureResult.Failure(
                    ErrorCodes.INTERNAL_ERROR,
                    null,
                    "Transparent margin composition failed: " + ex.Message);
            }

            transform = new SourceToOutputTransform(
                (double)effectiveMargin,
                (double)effectiveMargin,
                1.0,
                1.0,
                srcW,
                srcH,
                outW,
                outH);

            IsolatedCaptureResult result = new IsolatedCaptureResult();
            result.Ok = true;
            result.Code = ErrorCodes.OK;
            result.Subcode = null;
            result.Message = effectiveMargin > 0
                ? "Applied transparent margin composition (non-WGC post-capture framing)."
                : "Rendered captured window bitmap without extra margin.";
            result.Image = output;
            // Honest tagging: ApplyTransparentMarginAndShadow frames an acquired bitmap and is NOT WGC isolation.
            result.TrulyIsolated = false;
            result.TransparentMarginApplied = effectiveMargin > 0;
            result.MarginPx = effectiveMargin;
            result.Transform = transform;
            return result;
        }

        private static bool ProbeGdiPlusAlphaSupport()
        {
            try
            {
                using (Bitmap probe = new Bitmap(2, 2, PixelFormat.Format32bppArgb))
                using (Graphics g = Graphics.FromImage(probe))
                {
                    g.Clear(Color.Transparent);
                }
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static void GetTrueWindowsVersion(out int major, out int minor, out int build)
        {
            Version v = Environment.OSVersion.Version;
            major = v.Major;
            minor = v.Minor;
            build = v.Build;

            try
            {
                RTL_OSVERSIONINFOW info = new RTL_OSVERSIONINFOW();
                info.dwOSVersionInfoSize = Marshal.SizeOf(typeof(RTL_OSVERSIONINFOW));
                if (RtlGetVersion(ref info) == 0 && info.dwMajorVersion > 0)
                {
                    major = (int)info.dwMajorVersion;
                    minor = (int)info.dwMinorVersion;
                    build = (int)info.dwBuildNumber;
                }
            }
            catch (Exception)
            {
            }
        }

        private static bool ProbeWgcActivationFactory(out string reason)
        {
            const int RO_INIT_MULTITHREADED = 1;
            const int S_OK = 0;
            const int S_FALSE = 1;
            const int RPC_E_CHANGED_MODE = unchecked((int)0x80010106);

            bool shouldUninit = false;
            IntPtr hClassId = IntPtr.Zero;
            IntPtr factory = IntPtr.Zero;

            try
            {
                int initHr = RoInitialize(RO_INIT_MULTITHREADED);
                if (initHr == S_OK || initHr == S_FALSE)
                {
                    shouldUninit = true;
                }
                else if (initHr != RPC_E_CHANGED_MODE)
                {
                    reason = string.Format(CultureInfo.InvariantCulture, "WinRT initialization failed (HRESULT 0x{0:X8}).", initHr);
                    return false;
                }

                string className = "Windows.Graphics.Capture.GraphicsCaptureItem";
                int strHr = WindowsCreateString(className, className.Length, out hClassId);
                if (strHr != S_OK || hClassId == IntPtr.Zero)
                {
                    reason = string.Format(CultureInfo.InvariantCulture, "WindowsCreateString failed (HRESULT 0x{0:X8}).", strHr);
                    return false;
                }

                Guid iidInterop = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
                int facHr = RoGetActivationFactory(hClassId, ref iidInterop, out factory);
                if (facHr == S_OK && factory != IntPtr.Zero)
                {
                    reason = "Windows.Graphics.Capture.GraphicsCaptureItem IGraphicsCaptureItemInterop factory is available.";
                    return true;
                }

                reason = string.Format(CultureInfo.InvariantCulture, "WGC activation factory unavailable (HRESULT 0x{0:X8}).", facHr);
                return false;
            }
            catch (DllNotFoundException ex)
            {
                reason = "WinRT combase runtime unavailable: " + ex.Message;
                return false;
            }
            catch (EntryPointNotFoundException ex)
            {
                reason = "WinRT combase entry point unavailable: " + ex.Message;
                return false;
            }
            catch (Exception ex)
            {
                reason = "WGC probe failed: " + ex.Message;
                return false;
            }
            finally
            {
                if (factory != IntPtr.Zero)
                {
                    try { Marshal.Release(factory); }
                    catch (Exception) { }
                }
                if (hClassId != IntPtr.Zero)
                {
                    try { WindowsDeleteString(hClassId); }
                    catch (Exception) { }
                }
                if (shouldUninit)
                {
                    try { RoUninitialize(); }
                    catch (Exception) { }
                }
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct RTL_OSVERSIONINFOW
        {
            public int dwOSVersionInfoSize;
            public uint dwMajorVersion;
            public uint dwMinorVersion;
            public uint dwBuildNumber;
            public uint dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szCSDVersion;
        }

        [DllImport("ntdll.dll")]
        private static extern int RtlGetVersion(ref RTL_OSVERSIONINFOW lpVersionInformation);

        [DllImport("combase.dll")]
        private static extern int RoInitialize(int initType);

        [DllImport("combase.dll")]
        private static extern void RoUninitialize();

        [DllImport("combase.dll", CharSet = CharSet.Unicode)]
        private static extern int WindowsCreateString(string sourceString, int length, out IntPtr hstring);

        [DllImport("combase.dll")]
        private static extern int WindowsDeleteString(IntPtr hstring);

        [DllImport("combase.dll")]
        private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
    }
}
