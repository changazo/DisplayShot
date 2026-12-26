using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace DisplayShot.Common
{
    public struct IntRect : IEquatable<IntRect>
    {
        public static readonly IntRect Empty = new IntRect(0, 0, 0, 0);

        private int _x;
        private int _y;
        private int _width;
        private int _height;

        public IntRect(int x, int y, int width, int height)
        {
            _x = x;
            _y = y;
            _width = width;
            _height = height;
        }

        public int X
        {
            get { return _x; }
            set { _x = value; }
        }

        public int Y
        {
            get { return _y; }
            set { _y = value; }
        }

        public int Width
        {
            get { return _width; }
            set { _width = value; }
        }

        public int Height
        {
            get { return _height; }
            set { _height = value; }
        }

        public int Left { get { return _x; } }
        public int Top { get { return _y; } }
        public int Right { get { return _x + _width; } }
        public int Bottom { get { return _y + _height; } }
        public bool IsEmpty { get { return _width <= 0 || _height <= 0; } }

        public long Area
        {
            get
            {
                if (IsEmpty)
                {
                    return 0L;
                }
                return (long)_width * (long)_height;
            }
        }

        public bool Contains(int x, int y)
        {
            if (IsEmpty)
            {
                return false;
            }
            return (long)x >= _x
                && (long)x < (long)_x + _width
                && (long)y >= _y
                && (long)y < (long)_y + _height;
        }

        public bool ContainsRect(IntRect inner)
        {
            if (IsEmpty || inner.IsEmpty)
            {
                return false;
            }
            return (long)inner._x >= _x
                && (long)inner._y >= _y
                && (long)inner._x + inner._width <= (long)_x + _width
                && (long)inner._y + inner._height <= (long)_y + _height;
        }

        public static IntRect Intersect(IntRect a, IntRect b)
        {
            if (a.IsEmpty || b.IsEmpty)
            {
                return Empty;
            }
            long left = Math.Max((long)a._x, (long)b._x);
            long top = Math.Max((long)a._y, (long)b._y);
            long right = Math.Min((long)a._x + a._width, (long)b._x + b._width);
            long bottom = Math.Min((long)a._y + a._height, (long)b._y + b._height);
            if (right <= left || bottom <= top)
            {
                return Empty;
            }
            return new IntRect((int)left, (int)top, (int)(right - left), (int)(bottom - top));
        }

        public static IntRect Union(IntRect a, IntRect b)
        {
            if (a.IsEmpty)
            {
                return b;
            }
            if (b.IsEmpty)
            {
                return a;
            }
            long left = Math.Min((long)a._x, (long)b._x);
            long top = Math.Min((long)a._y, (long)b._y);
            long right = Math.Max((long)a._x + a._width, (long)b._x + b._width);
            long bottom = Math.Max((long)a._y + a._height, (long)b._y + b._height);
            return new IntRect((int)left, (int)top, (int)(right - left), (int)(bottom - top));
        }

        public IntRect Offset(int dx, int dy)
        {
            return new IntRect(_x + dx, _y + dy, _width, _height);
        }

        public static IntRect FromLtrb(int l, int t, int r, int b)
        {
            return new IntRect(l, t, r - l, b - t);
        }

        public Rectangle ToDrawingRectangle()
        {
            return new Rectangle(_x, _y, _width, _height);
        }

        public static IntRect FromDrawingRectangle(Rectangle r)
        {
            return new IntRect(r.X, r.Y, r.Width, r.Height);
        }

        public bool Equals(IntRect other)
        {
            return _x == other._x
                && _y == other._y
                && _width == other._width
                && _height == other._height;
        }

        public override bool Equals(object obj)
        {
            if (!(obj is IntRect))
            {
                return false;
            }
            return Equals((IntRect)obj);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 31 + _x;
                hash = hash * 31 + _y;
                hash = hash * 31 + _width;
                hash = hash * 31 + _height;
                return hash;
            }
        }

        public static bool operator ==(IntRect left, IntRect right)
        {
            return left.Equals(right);
        }

        public static bool operator !=(IntRect left, IntRect right)
        {
            return !left.Equals(right);
        }

        public override string ToString()
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{{X={0},Y={1},Width={2},Height={3}}}",
                _x,
                _y,
                _width,
                _height);
        }
    }

    public sealed class SourceToOutputTransform
    {
        public SourceToOutputTransform()
        {
            ScaleX = 1.0;
            ScaleY = 1.0;
        }

        public SourceToOutputTransform(
            double offsetX,
            double offsetY,
            double scaleX,
            double scaleY,
            int sourceWidth,
            int sourceHeight,
            int outputWidth,
            int outputHeight)
        {
            OffsetX = offsetX;
            OffsetY = offsetY;
            ScaleX = scaleX;
            ScaleY = scaleY;
            SourceWidth = sourceWidth;
            SourceHeight = sourceHeight;
            OutputWidth = outputWidth;
            OutputHeight = outputHeight;
        }

        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public double ScaleX { get; set; }
        public double ScaleY { get; set; }
        public int SourceWidth { get; set; }
        public int SourceHeight { get; set; }
        public int OutputWidth { get; set; }
        public int OutputHeight { get; set; }

        public static SourceToOutputTransform Identity(int w, int h)
        {
            return new SourceToOutputTransform(0.0, 0.0, 1.0, 1.0, w, h, w, h);
        }

        public void MapPoint(double sx, double sy, out double ox, out double oy)
        {
            ox = OffsetX + sx * ScaleX;
            oy = OffsetY + sy * ScaleY;
        }
    }

    public static class GeometryMath
    {
        public static Rectangle NormalizedRect(Point a, Point b)
        {
            return Rectangle.FromLTRB(
                Math.Min(a.X, b.X),
                Math.Min(a.Y, b.Y),
                Math.Max(a.X, b.X),
                Math.Max(a.Y, b.Y));
        }

        public static Point SnapTo45(Point a, Point b)
        {
            int dx = b.X - a.X;
            int dy = b.Y - a.Y;
            double angle = Math.Atan2(dy, dx);
            double step = Math.PI / 4;
            double snapped = Math.Round(angle / step) * step;
            double len = Math.Sqrt(dx * dx + dy * dy);
            int sx = (int)Math.Round(Math.Cos(snapped));
            int sy = (int)Math.Round(Math.Sin(snapped));
            if (sx != 0 && sy != 0)
            {
                int d = (int)Math.Round(len / Math.Sqrt(2));
                return new Point(a.X + sx * d, a.Y + sy * d);
            }
            return new Point(a.X + sx * (int)Math.Round(len), a.Y + sy * (int)Math.Round(len));
        }

        public static Point[] ComputeArrowTriangle(Point a, Point b, int width, out Point shaftEnd)
        {
            double dx = b.X - a.X;
            double dy = b.Y - a.Y;
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1)
            {
                shaftEnd = b;
                return new Point[0];
            }
            double ux = dx / len;
            double uy = dy / len;
            double head = Math.Min(len, 10 + 3.5 * width);
            double half = head * 0.5;
            double bx = b.X - ux * head;
            double by = b.Y - uy * head;
            shaftEnd = new Point((int)Math.Round(bx + ux), (int)Math.Round(by + uy));
            return new Point[]
            {
                b,
                new Point((int)Math.Round(bx - uy * half), (int)Math.Round(by + ux * half)),
                new Point((int)Math.Round(bx + uy * half), (int)Math.Round(by - ux * half))
            };
        }

        public static bool TryComputePixelBytes(
            int width,
            int height,
            int bytesPerPixel,
            long maxPixels,
            long maxBytes,
            out long pixels,
            out long bytes,
            out string error)
        {
            pixels = 0L;
            bytes = 0L;

            if (width <= 0 || height <= 0)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Image dimensions must be positive (got {0}x{1}).",
                    width,
                    height);
                return false;
            }
            if (bytesPerPixel <= 0)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Bytes per pixel must be positive (got {0}).",
                    bytesPerPixel);
                return false;
            }

            long p;
            long b;
            try
            {
                checked
                {
                    p = (long)width * (long)height;
                    b = p * (long)bytesPerPixel;
                }
            }
            catch (OverflowException)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Pixel or byte count overflowed 64-bit integer for {0}x{1} at {2} bpp.",
                    width,
                    height,
                    bytesPerPixel);
                return false;
            }

            if (p > maxPixels)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Pixel count {0} exceeds maximum allowed {1}.",
                    p,
                    maxPixels);
                return false;
            }

            if (b > maxBytes)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Byte size {0} exceeds maximum allowed {1}.",
                    b,
                    maxBytes);
                return false;
            }

            pixels = p;
            bytes = b;
            error = null;
            return true;
        }

        public static bool TryValidateRectInImage(IntRect rect, int imageWidth, int imageHeight, out string error)
        {
            if (imageWidth <= 0 || imageHeight <= 0)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Image dimensions must be positive (got {0}x{1}).",
                    imageWidth,
                    imageHeight);
                return false;
            }
            if (rect.IsEmpty)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Rectangle dimensions must be positive (got {0}x{1}).",
                    rect.Width,
                    rect.Height);
                return false;
            }
            if (rect.X < 0 || rect.Y < 0
                || (long)rect.X + rect.Width > imageWidth
                || (long)rect.Y + rect.Height > imageHeight)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Rectangle {0} is out of image bounds 0..{1} x 0..{2}.",
                    rect.ToString(),
                    imageWidth,
                    imageHeight);
                return false;
            }

            error = null;
            return true;
        }

        public static bool TryValidatePointInImage(int x, int y, int imageWidth, int imageHeight, out string error)
        {
            if (imageWidth <= 0 || imageHeight <= 0)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Image dimensions must be positive (got {0}x{1}).",
                    imageWidth,
                    imageHeight);
                return false;
            }
            if (x < 0 || y < 0 || x >= imageWidth || y >= imageHeight)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Point ({0}, {1}) is out of image bounds [0, {2}) x [0, {3}).",
                    x,
                    y,
                    imageWidth,
                    imageHeight);
                return false;
            }

            error = null;
            return true;
        }

        public static bool TryValidateDesktopTopology(
            IntRect[] previousMonitors,
            IntRect[] currentMonitors,
            IntRect targetRect,
            out string error)
        {
            if (currentMonitors == null || currentMonitors.Length == 0)
            {
                error = "No current monitors are available.";
                return false;
            }

            for (int i = 0; i < currentMonitors.Length; i++)
            {
                if (currentMonitors[i].IsEmpty)
                {
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "Current monitor at index {0} has non-positive bounds {1}.",
                        i,
                        currentMonitors[i].ToString());
                    return false;
                }
            }

            if (targetRect.IsEmpty)
            {
                error = "Target rectangle must have positive width and height.";
                return false;
            }

            if (previousMonitors != null)
            {
                if (previousMonitors.Length != currentMonitors.Length)
                {
                    error = string.Format(
                        CultureInfo.InvariantCulture,
                        "Monitor count changed from {0} to {1}.",
                        previousMonitors.Length,
                        currentMonitors.Length);
                    return false;
                }

                IntRect[] prevSorted = (IntRect[])previousMonitors.Clone();
                IntRect[] currSorted = (IntRect[])currentMonitors.Clone();
                Array.Sort(prevSorted, CompareRects);
                Array.Sort(currSorted, CompareRects);

                for (int i = 0; i < prevSorted.Length; i++)
                {
                    if (!prevSorted[i].Equals(currSorted[i]))
                    {
                        error = string.Format(
                            CultureInfo.InvariantCulture,
                            "Monitor bounds changed: expected {0}, found {1}.",
                            prevSorted[i].ToString(),
                            currSorted[i].ToString());
                        return false;
                    }
                }
            }

            bool intersectsAny = false;
            IntRect unionBounds = currentMonitors[0];
            for (int i = 0; i < currentMonitors.Length; i++)
            {
                if (i > 0)
                {
                    unionBounds = IntRect.Union(unionBounds, currentMonitors[i]);
                }
                if (!IntRect.Intersect(targetRect, currentMonitors[i]).IsEmpty)
                {
                    intersectsAny = true;
                }
            }

            if (!intersectsAny)
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Target rectangle {0} does not intersect any current monitor.",
                    targetRect.ToString());
                return false;
            }

            if (targetRect.Equals(unionBounds))
            {
                error = null;
                return true;
            }

            int rightX = targetRect.Right - 1;
            int bottomY = targetRect.Bottom - 1;
            if (!AnyMonitorContains(currentMonitors, targetRect.Left, targetRect.Top)
                || !AnyMonitorContains(currentMonitors, rightX, targetRect.Top)
                || !AnyMonitorContains(currentMonitors, targetRect.Left, bottomY)
                || !AnyMonitorContains(currentMonitors, rightX, bottomY))
            {
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Target rectangle {0} extends outside monitor bounds or covers a monitor gap unevenly.",
                    targetRect.ToString());
                return false;
            }

            error = null;
            return true;
        }

        private static bool AnyMonitorContains(IntRect[] monitors, int x, int y)
        {
            for (int i = 0; i < monitors.Length; i++)
            {
                if (monitors[i].Contains(x, y))
                {
                    return true;
                }
            }
            return false;
        }

        private static int CompareRects(IntRect a, IntRect b)
        {
            int c = a.X.CompareTo(b.X);
            if (c != 0) return c;
            c = a.Y.CompareTo(b.Y);
            if (c != 0) return c;
            c = a.Width.CompareTo(b.Width);
            if (c != 0) return c;
            return a.Height.CompareTo(b.Height);
        }
    }
}
