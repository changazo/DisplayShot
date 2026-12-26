using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using DisplayShot.Common;

namespace DisplayShot.Eccentric.Core
{
    public sealed class EccentricRenderResult : IDisposable
    {
        public Bitmap Image;
        public SourceToOutputTransform Transform;
        public List<string> Warnings;
        public bool ContainsRedactions;
        public bool RedactionVerified;
        public bool HasCosmeticBlurOrPixelate;

        public EccentricRenderResult()
        {
            Warnings = new List<string>();
        }

        public void Dispose()
        {
            if (Image != null)
            {
                Image.Dispose();
                Image = null;
            }
        }
    }

    public static class EccentricRenderer
    {
        public const string GaussianBlurCosmeticWarning = "Gaussian blur is cosmetic only and is not secure redaction.";

        public static EccentricRenderResult Render(Bitmap source, IList<AnnotationObject> objects)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }

            Bitmap result = ImageFileCodec.CloneClean32bppArgb(source);
            EccentricRenderResult renderResult = new EccentricRenderResult();
            renderResult.Transform = SourceToOutputTransform.Identity(result.Width, result.Height);
            renderResult.RedactionVerified = true;

            try
            {
                List<AnnotationObject> ordered = OrderObjectsStable(objects);
                List<AnnotationObject> spotlights = new List<AnnotationObject>();
                for (int i = 0; i < ordered.Count; i++)
                {
                    if (ordered[i] != null && ordered[i].Kind == AnnotationKind.Spotlight)
                    {
                        spotlights.Add(ordered[i]);
                    }
                }

                using (Graphics g = Graphics.FromImage(result))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                    // ANN-03: Spotlight dim overlay covering entire image except union of spotlight rects
                    if (spotlights.Count > 0)
                    {
                        RenderSpotlights(result, g, spotlights);
                    }

                    for (int i = 0; i < ordered.Count; i++)
                    {
                        AnnotationObject obj = ordered[i];
                        if (obj == null || obj.Kind == AnnotationKind.Spotlight)
                        {
                            continue;
                        }

                        switch (obj.Kind)
                        {
                            case AnnotationKind.Rectangle:
                            case AnnotationKind.Oval:
                            case AnnotationKind.Line:
                            case AnnotationKind.Arrow:
                            case AnnotationKind.Brush:
                                CommonRenderer.RenderBasicObject(result, g, obj);
                                break;

                            case AnnotationKind.Pixelate:
                                CommonRenderer.RenderBasicObject(result, g, obj);
                                renderResult.HasCosmeticBlurOrPixelate = true;
                                break;

                            case AnnotationKind.Text:
                                if (obj.HasBackground)
                                {
                                    RenderTextWithCapsule(g, obj);
                                }
                                else
                                {
                                    CommonRenderer.RenderBasicObject(result, g, obj);
                                }
                                break;

                            case AnnotationKind.Highlight:
                                g.Flush();
                                RenderHighlightSinglePass(result, obj);
                                break;

                            case AnnotationKind.Step:
                                RenderStepBadge(g, obj);
                                break;

                            case AnnotationKind.Blur:
                                g.Flush();
                                RenderBlurRegion(result, obj);
                                renderResult.HasCosmeticBlurOrPixelate = true;
                                AddUniqueWarning(renderResult.Warnings, GaussianBlurCosmeticWarning);
                                break;

                            case AnnotationKind.Redact:
                                g.Flush();
                                Color maskColor = Color.FromArgb(255, Color.FromArgb(obj.ColorArgb));
                                FillOpaqueRectLockBits(result, new Rectangle(obj.X, obj.Y, obj.Width, obj.Height), maskColor);
                                renderResult.ContainsRedactions = true;
                                break;

                            default:
                                throw new NotSupportedException("Unsupported annotation kind '" + AnnotationKindHelper.ToWireString(obj.Kind) + "'.");
                        }
                    }

                    g.Flush();
                }

                // Post-render redaction verification pass (R-31 / §3.2)
                bool verified;
                ApplyAndVerifyFinalRedactions(result, ordered, out verified);
                renderResult.RedactionVerified = verified;

                renderResult.Image = result;
                result = null;
                return renderResult;
            }
            finally
            {
                if (result != null)
                {
                    result.Dispose();
                }
            }
        }

        public static Color SamplePixel(
            Bitmap source,
            Bitmap composite,
            int x,
            int y,
            bool useComposite,
            out string hex,
            out string rgb,
            out string error)
        {
            Bitmap target = useComposite ? composite : source;
            if (target == null)
            {
                hex = null;
                rgb = null;
                error = useComposite ? "Composite bitmap cannot be null." : "Source bitmap cannot be null.";
                return Color.Empty;
            }

            Color color;
            if (!ImageFileCodec.TrySamplePixel(target, x, y, out color, out hex, out rgb, out error))
            {
                return Color.Empty;
            }
            return color;
        }

        static readonly int[][] CachedGaussianKernelsQ16 = new int[31][];

        static int[] GetGaussianKernelQ16(int radius)
        {
            int[] cached = CachedGaussianKernelsQ16[radius];
            if (cached != null) return cached;

            int size = radius * 2 + 1;
            double[] raw = new double[size];
            double sigma = Math.Max(0.8, radius * 0.5);
            double twoSigmaSq = 2.0 * sigma * sigma;
            double sum = 0.0;
            for (int i = -radius; i <= radius; i++)
            {
                double val = Math.Exp(-(i * i) / twoSigmaSq);
                raw[i + radius] = val;
                sum += val;
            }

            int[] q16 = new int[size];
            int qSum = 0;
            for (int i = 0; i < size; i++)
            {
                int v = (int)Math.Round((raw[i] / sum) * 65536.0);
                q16[i] = v;
                qSum += v;
            }
            q16[radius] += (65536 - qSum);
            CachedGaussianKernelsQ16[radius] = q16;
            return q16;
        }

        public static void ApplyGaussianBlur(Bitmap bmp, Rectangle region, int radius)
        {
            if (bmp == null)
            {
                return;
            }

            Rectangle clipped = Rectangle.Intersect(region, new Rectangle(0, 0, bmp.Width, bmp.Height));
            if (clipped.Width <= 0 || clipped.Height <= 0)
            {
                return;
            }

            int r = radius < 1 ? 1 : (radius > 30 ? 30 : radius);
            int[] kernel = GetGaussianKernelQ16(r);
            int kSize = kernel.Length;

            Rectangle fullRect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(fullRect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int w = clipped.Width;
                int h = clipped.Height;
                int rowBytes = w * 4;
                int byteCount = rowBytes * h;
                byte[] bufA = new byte[byteCount];
                byte[] bufB = new byte[byteCount];

                CopyRegionFromBitmapData(data, clipped, bufA, rowBytes);

                int xInteriorStart = Math.Min(r, w);
                int xInteriorEnd = Math.Max(xInteriorStart, w - r);
                int yInteriorStart = Math.Min(r, h);
                int yInteriorEnd = Math.Max(yInteriorStart, h - r);

                // Horizontal pass: bufA -> bufB (branchless interior, clamped borders)
                for (int y = 0; y < h; y++)
                {
                    int rowBase = y * rowBytes;
                    int dIdx = rowBase;

                    // Left border
                    for (int x = 0; x < xInteriorStart; x++, dIdx += 4)
                    {
                        int sumB = 32768, sumG = 32768, sumR = 32768, sumA = 32768;
                        for (int k = 0; k < kSize; k++)
                        {
                            int sx = x + k - r;
                            if (sx < 0) sx = 0;
                            else if (sx >= w) sx = w - 1;
                            int sIdx = rowBase + (sx << 2);
                            int wgt = kernel[k];
                            sumB += bufA[sIdx] * wgt;
                            sumG += bufA[sIdx + 1] * wgt;
                            sumR += bufA[sIdx + 2] * wgt;
                            sumA += bufA[sIdx + 3] * wgt;
                        }
                        bufB[dIdx] = (byte)(sumB >> 16);
                        bufB[dIdx + 1] = (byte)(sumG >> 16);
                        bufB[dIdx + 2] = (byte)(sumR >> 16);
                        bufB[dIdx + 3] = (byte)(sumA >> 16);
                    }

                    // Interior (zero bounds clamping)
                    for (int x = xInteriorStart; x < xInteriorEnd; x++, dIdx += 4)
                    {
                        int sumB = 32768, sumG = 32768, sumR = 32768, sumA = 32768;
                        int sIdx = rowBase + ((x - r) << 2);
                        for (int k = 0; k < kSize; k++, sIdx += 4)
                        {
                            int wgt = kernel[k];
                            sumB += bufA[sIdx] * wgt;
                            sumG += bufA[sIdx + 1] * wgt;
                            sumR += bufA[sIdx + 2] * wgt;
                            sumA += bufA[sIdx + 3] * wgt;
                        }
                        bufB[dIdx] = (byte)(sumB >> 16);
                        bufB[dIdx + 1] = (byte)(sumG >> 16);
                        bufB[dIdx + 2] = (byte)(sumR >> 16);
                        bufB[dIdx + 3] = (byte)(sumA >> 16);
                    }

                    // Right border
                    for (int x = xInteriorEnd; x < w; x++, dIdx += 4)
                    {
                        int sumB = 32768, sumG = 32768, sumR = 32768, sumA = 32768;
                        for (int k = 0; k < kSize; k++)
                        {
                            int sx = x + k - r;
                            if (sx < 0) sx = 0;
                            else if (sx >= w) sx = w - 1;
                            int sIdx = rowBase + (sx << 2);
                            int wgt = kernel[k];
                            sumB += bufA[sIdx] * wgt;
                            sumG += bufA[sIdx + 1] * wgt;
                            sumR += bufA[sIdx + 2] * wgt;
                            sumA += bufA[sIdx + 3] * wgt;
                        }
                        bufB[dIdx] = (byte)(sumB >> 16);
                        bufB[dIdx + 1] = (byte)(sumG >> 16);
                        bufB[dIdx + 2] = (byte)(sumR >> 16);
                        bufB[dIdx + 3] = (byte)(sumA >> 16);
                    }
                }

                // Vertical pass: bufB -> bufA (reuse bufA, branchless interior)
                int[] rowOffs = new int[kSize];
                for (int y = 0; y < h; y++)
                {
                    int rowBase = y * rowBytes;
                    bool interiorY = y >= yInteriorStart && y < yInteriorEnd;
                    if (!interiorY)
                    {
                        for (int k = 0; k < kSize; k++)
                        {
                            int sy = y + k - r;
                            if (sy < 0) sy = 0;
                            else if (sy >= h) sy = h - 1;
                            rowOffs[k] = sy * rowBytes;
                        }
                        for (int xOff = 0; xOff < rowBytes; xOff += 4)
                        {
                            int sumB = 32768, sumG = 32768, sumR = 32768, sumA = 32768;
                            for (int k = 0; k < kSize; k++)
                            {
                                int sIdx = rowOffs[k] + xOff;
                                int wgt = kernel[k];
                                sumB += bufB[sIdx] * wgt;
                                sumG += bufB[sIdx + 1] * wgt;
                                sumR += bufB[sIdx + 2] * wgt;
                                sumA += bufB[sIdx + 3] * wgt;
                            }
                            int dIdx = rowBase + xOff;
                            bufA[dIdx] = (byte)(sumB >> 16);
                            bufA[dIdx + 1] = (byte)(sumG >> 16);
                            bufA[dIdx + 2] = (byte)(sumR >> 16);
                            bufA[dIdx + 3] = (byte)(sumA >> 16);
                        }
                    }
                    else
                    {
                        int topRowBase = (y - r) * rowBytes;
                        for (int xOff = 0; xOff < rowBytes; xOff += 4)
                        {
                            int sumB = 32768, sumG = 32768, sumR = 32768, sumA = 32768;
                            int sIdx = topRowBase + xOff;
                            for (int k = 0; k < kSize; k++, sIdx += rowBytes)
                            {
                                int wgt = kernel[k];
                                sumB += bufB[sIdx] * wgt;
                                sumG += bufB[sIdx + 1] * wgt;
                                sumR += bufB[sIdx + 2] * wgt;
                                sumA += bufB[sIdx + 3] * wgt;
                            }
                            int dIdx = rowBase + xOff;
                            bufA[dIdx] = (byte)(sumB >> 16);
                            bufA[dIdx + 1] = (byte)(sumG >> 16);
                            bufA[dIdx + 2] = (byte)(sumR >> 16);
                            bufA[dIdx + 3] = (byte)(sumA >> 16);
                        }
                    }
                }

                CopyRegionToBitmapData(data, clipped, bufA, rowBytes);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        public static bool VerifyOpaqueMaskCoverage(Bitmap bmp, Rectangle rect, Color expectedOpaque)
        {
            if (bmp == null || rect.Width <= 0 || rect.Height <= 0)
            {
                return false;
            }

            Rectangle clipped = Rectangle.Intersect(rect, new Rectangle(0, 0, bmp.Width, bmp.Height));
            if (clipped.Width <= 0 || clipped.Height <= 0)
            {
                return false;
            }

            Rectangle fullRect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(fullRect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                return VerifyOpaqueMaskCoverageLocked(data, clipped, expectedOpaque);
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static bool VerifyOpaqueMaskCoverageLocked(BitmapData data, Rectangle clipped, Color expectedOpaque)
        {
            int w = clipped.Width;
            int h = clipped.Height;
            int rowBytes = w * 4;
            byte[] rowBuf = new byte[rowBytes];
            long baseScan0 = data.Scan0.ToInt64();
            long xByteOffset = (long)clipped.X * 4;
            byte eb = expectedOpaque.B, eg = expectedOpaque.G, er = expectedOpaque.R;

            for (int y = 0; y < h; y++)
            {
                IntPtr rowPtr = new IntPtr(baseScan0 + (long)(clipped.Y + y) * data.Stride + xByteOffset);
                Marshal.Copy(rowPtr, rowBuf, 0, rowBytes);
                for (int idx = 0; idx < rowBytes; idx += 4)
                {
                    if (rowBuf[idx] != eb || rowBuf[idx + 1] != eg || rowBuf[idx + 2] != er || rowBuf[idx + 3] != 255)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        public static void ApplyAndVerifyFinalRedactions(Bitmap bmp, IList<AnnotationObject> objects, out bool verified)
        {
            if (bmp == null)
            {
                verified = false;
                return;
            }

            if (objects == null || objects.Count == 0)
            {
                verified = true;
                return;
            }

            List<Rectangle> rects = new List<Rectangle>();
            List<Color> colors = new List<Color>();
            Rectangle imgBounds = new Rectangle(0, 0, bmp.Width, bmp.Height);

            for (int i = 0; i < objects.Count; i++)
            {
                AnnotationObject obj = objects[i];
                if (obj == null || obj.Kind != AnnotationKind.Redact)
                {
                    continue;
                }

                Rectangle clipped = Rectangle.Intersect(new Rectangle(obj.X, obj.Y, obj.Width, obj.Height), imgBounds);
                if (clipped.Width > 0 && clipped.Height > 0)
                {
                    rects.Add(clipped);
                    colors.Add(Color.FromArgb(255, Color.FromArgb(obj.ColorArgb)));
                }
            }

            if (rects.Count == 0)
            {
                verified = true;
                return;
            }

            // Fill and verify all final redaction masks in a single LockBits pass
            Rectangle fullRect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(fullRect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                long baseScan0 = data.Scan0.ToInt64();
                int stride = data.Stride;
                for (int i = 0; i < rects.Count; i++)
                {
                    Rectangle clipped = rects[i];
                    Color c = colors[i];
                    int rowBytes = clipped.Width * 4;
                    byte[] rowBuf = new byte[rowBytes];
                    byte b = c.B, g = c.G, r = c.R;
                    for (int idx = 0; idx < rowBytes; idx += 4)
                    {
                        rowBuf[idx] = b;
                        rowBuf[idx + 1] = g;
                        rowBuf[idx + 2] = r;
                        rowBuf[idx + 3] = 255;
                    }
                    long xByteOffset = (long)clipped.X * 4;
                    for (int y = 0; y < clipped.Height; y++)
                    {
                        IntPtr rowPtr = new IntPtr(baseScan0 + (long)(clipped.Y + y) * stride + xByteOffset);
                        Marshal.Copy(rowBuf, 0, rowPtr, rowBytes);
                    }
                }

                for (int i = 0; i < rects.Count; i++)
                {
                    bool occludedByDifferentColor = false;
                    for (int j = i + 1; j < rects.Count; j++)
                    {
                        if (rects[i].IntersectsWith(rects[j]) && colors[i].ToArgb() != colors[j].ToArgb())
                        {
                            occludedByDifferentColor = true;
                            break;
                        }
                    }

                    if (!occludedByDifferentColor)
                    {
                        if (!VerifyOpaqueMaskCoverageLocked(data, rects[i], colors[i]))
                        {
                            verified = false;
                            return;
                        }
                    }
                    else
                    {
                        if (!VerifyOverlappingRedactionCoverageLocked(data, rects, colors, i))
                        {
                            verified = false;
                            return;
                        }
                    }
                }

                verified = true;
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static bool VerifyOverlappingRedactionCoverageLocked(
            BitmapData data,
            List<Rectangle> rects,
            List<Color> colors,
            int index)
        {
            Rectangle target = rects[index];
            int w = target.Width;
            int h = target.Height;
            int rowBytes = w * 4;
            byte[] rowBuf = new byte[rowBytes];
            long baseScan0 = data.Scan0.ToInt64();
            long xByteOffset = (long)target.X * 4;

            for (int dy = 0; dy < h; dy++)
            {
                int py = target.Y + dy;
                IntPtr rowPtr = new IntPtr(baseScan0 + (long)py * data.Stride + xByteOffset);
                Marshal.Copy(rowPtr, rowBuf, 0, rowBytes);

                for (int dx = 0; dx < w; dx++)
                {
                    int px = target.X + dx;
                    Color expected = colors[index];
                    for (int j = rects.Count - 1; j > index; j--)
                    {
                        if (rects[j].Contains(px, py))
                        {
                            expected = colors[j];
                            break;
                        }
                    }

                    int idx = dx * 4;
                    if (rowBuf[idx] != expected.B
                        || rowBuf[idx + 1] != expected.G
                        || rowBuf[idx + 2] != expected.R
                        || rowBuf[idx + 3] != 255)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private static void RenderSpotlights(Bitmap target, Graphics g, List<AnnotationObject> spotlights)
        {
            AnnotationObject primary = spotlights[0];
            int colorArgb = primary.ColorArgb != 0 || !string.IsNullOrEmpty(primary.ColorHex)
                ? primary.ColorArgb
                : unchecked((int)0xFF000000);
            double opacity = primary.HasExplicitOpacity
                ? primary.Opacity
                : (primary.Opacity < 1.0 ? primary.Opacity : 0.55);

            Color dimColor = ApplyOpacity(Color.FromArgb(colorArgb), opacity);
            if (dimColor.A == 0)
            {
                return;
            }

            using (Region dimRegion = new Region(new Rectangle(0, 0, target.Width, target.Height)))
            {
                for (int i = 0; i < spotlights.Count; i++)
                {
                    AnnotationObject sp = spotlights[i];
                    Rectangle r = new Rectangle(sp.X, sp.Y, sp.Width, sp.Height);
                    if (r.Width > 0 && r.Height > 0)
                    {
                        dimRegion.Exclude(r);
                    }
                }

                SmoothingMode prevSmooth = g.SmoothingMode;
                PixelOffsetMode prevOffset = g.PixelOffsetMode;
                try
                {
                    g.SmoothingMode = SmoothingMode.None;
                    g.PixelOffsetMode = PixelOffsetMode.None;
                    using (SolidBrush dimBrush = new SolidBrush(dimColor))
                    {
                        g.FillRegion(dimBrush, dimRegion);
                    }
                }
                finally
                {
                    g.SmoothingMode = prevSmooth;
                    g.PixelOffsetMode = prevOffset;
                }
            }
        }

        private static void RenderTextWithCapsule(Graphics g, AnnotationObject obj)
        {
            Color fgColor = ApplyOpacity(Color.FromArgb(obj.ColorArgb), obj.Opacity);
            Color rawBg;
            if (obj.BackgroundArgb != 0 || !string.IsNullOrEmpty(obj.BackgroundHex))
            {
                rawBg = Color.FromArgb(obj.BackgroundArgb);
            }
            else
            {
                double lum = 0.299 * fgColor.R + 0.587 * fgColor.G + 0.114 * fgColor.B;
                rawBg = lum > 140.0 ? Color.FromArgb(216, 0, 0, 0) : Color.FromArgb(230, 255, 255, 255);
            }
            Color bgColor = ApplyOpacity(rawBg, obj.Opacity);

            using (Font font = CommonRenderer.ResolveFont(obj.FontFamily, obj.FontSizePx))
            {
                string text = obj.Text ?? "";
                SizeF measured = (obj.HasTextBoxSize && obj.Width > 0 && obj.Height > 0)
                    ? new SizeF(obj.Width, obj.Height)
                    : g.MeasureString(text, font);

                float padX = 8f;
                float padY = 4f;
                float capW = Math.Max(6f, measured.Width + padX * 2f);
                float capH = Math.Max(6f, measured.Height + padY * 2f);
                float radius = Math.Min(10f, Math.Min(capW, capH) * 0.4f);

                using (GraphicsPath capsule = CreateRoundedRectPath(obj.X, obj.Y, capW, capH, radius))
                using (SolidBrush bgBrush = new SolidBrush(bgColor))
                {
                    g.FillPath(bgBrush, capsule);
                }

                using (SolidBrush fgBrush = new SolidBrush(fgColor))
                {
                    if (obj.HasTextBoxSize && obj.Width > 0 && obj.Height > 0)
                    {
                        g.DrawString(text, font, fgBrush, new RectangleF(obj.X + padX, obj.Y + padY, obj.Width, obj.Height));
                    }
                    else
                    {
                        g.DrawString(text, font, fgBrush, new PointF(obj.X + padX, obj.Y + padY));
                    }
                }
            }
        }

        private static GraphicsPath CreateRoundedRectPath(float x, float y, float width, float height, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            float d = radius * 2f;
            if (d <= 0.5f || d > width || d > height)
            {
                path.AddRectangle(new RectangleF(x, y, width, height));
                path.CloseFigure();
                return path;
            }

            path.AddArc(x, y, d, d, 180f, 90f);
            path.AddArc(x + width - d, y, d, d, 270f, 90f);
            path.AddArc(x + width - d, y + height - d, d, d, 0f, 90f);
            path.AddArc(x, y + height - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        private static void RenderHighlightSinglePass(Bitmap target, AnnotationObject obj)
        {
            Color baseColor = Color.FromArgb(obj.ColorArgb);
            double op = obj.HasExplicitOpacity
                ? obj.Opacity
                : (obj.Opacity < 1.0 ? obj.Opacity : 0.35);
            double effectiveAlpha = (baseColor.A / 255.0) * op;
            if (effectiveAlpha <= 0.0)
            {
                return;
            }
            if (effectiveAlpha > 1.0)
            {
                effectiveAlpha = 1.0;
            }

            int widthPx = obj.WidthPx > 0 ? obj.WidthPx : 12;

            // Compute tight bounding box across all stroke points/segments to avoid allocating a full-desktop temporary bitmap
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            if (obj.Points != null)
            {
                for (int i = 0; i < obj.Points.Count; i++)
                {
                    Point pt = obj.Points[i];
                    if (pt.X < minX) minX = pt.X;
                    if (pt.Y < minY) minY = pt.Y;
                    if (pt.X > maxX) maxX = pt.X;
                    if (pt.Y > maxY) maxY = pt.Y;
                }
            }
            if (obj.Segments != null)
            {
                for (int s = 0; s < obj.Segments.Count; s++)
                {
                    List<Point> seg = obj.Segments[s];
                    if (seg == null) continue;
                    for (int i = 0; i < seg.Count; i++)
                    {
                        Point pt = seg[i];
                        if (pt.X < minX) minX = pt.X;
                        if (pt.Y < minY) minY = pt.Y;
                        if (pt.X > maxX) maxX = pt.X;
                        if (pt.Y > maxY) maxY = pt.Y;
                    }
                }
            }
            if (minX > maxX || minY > maxY)
            {
                return;
            }

            int pad = (widthPx + 1) / 2 + 4;
            Rectangle clipBounds = Rectangle.Intersect(
                Rectangle.FromLTRB(minX - pad, minY - pad, maxX + pad + 1, maxY + pad + 1),
                new Rectangle(0, 0, target.Width, target.Height));
            if (clipBounds.Width <= 0 || clipBounds.Height <= 0)
            {
                return;
            }

            Color opaqueStroke = Color.FromArgb(255, baseColor.R, baseColor.G, baseColor.B);

            using (Bitmap layer = new Bitmap(clipBounds.Width, clipBounds.Height, PixelFormat.Format32bppArgb))
            {
                using (Graphics lg = Graphics.FromImage(layer))
                {
                    lg.Clear(Color.Transparent);
                    lg.TranslateTransform(-clipBounds.X, -clipBounds.Y);
                    lg.SmoothingMode = SmoothingMode.AntiAlias;
                    lg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    lg.CompositingMode = CompositingMode.SourceOver;

                    using (Pen pen = new Pen(opaqueStroke, widthPx))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;

                        if (obj.Points != null && obj.Points.Count >= 2)
                        {
                            lg.DrawLines(pen, obj.Points.ToArray());
                        }
                        else if (obj.Points != null && obj.Points.Count == 1)
                        {
                            using (SolidBrush dotBrush = new SolidBrush(opaqueStroke))
                            {
                                float r = widthPx * 0.5f;
                                lg.FillEllipse(dotBrush, obj.Points[0].X - r, obj.Points[0].Y - r, widthPx, widthPx);
                            }
                        }

                        if (obj.Segments != null)
                        {
                            for (int i = 0; i < obj.Segments.Count; i++)
                            {
                                List<Point> seg = obj.Segments[i];
                                if (seg != null && seg.Count >= 2)
                                {
                                    lg.DrawLines(pen, seg.ToArray());
                                }
                                else if (seg != null && seg.Count == 1)
                                {
                                    using (SolidBrush dotBrush = new SolidBrush(opaqueStroke))
                                    {
                                        float r = widthPx * 0.5f;
                                        lg.FillEllipse(dotBrush, seg[0].X - r, seg[0].Y - r, widthPx, widthPx);
                                    }
                                }
                            }
                        }
                    }

                    lg.Flush();
                }

                CompositeSinglePassLockBits(target, layer, clipBounds, effectiveAlpha);
            }
        }

        private static void CompositeSinglePassLockBits(Bitmap target, Bitmap layer, Rectangle targetBounds, double opacity)
        {
            Rectangle dstRect = new Rectangle(0, 0, target.Width, target.Height);
            Rectangle srcRect = new Rectangle(0, 0, layer.Width, layer.Height);
            BitmapData dstData = target.LockBits(dstRect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            BitmapData srcData = layer.LockBits(srcRect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int w = targetBounds.Width;
                int h = targetBounds.Height;
                int rowBytes = w * 4;
                byte[] dstRow = new byte[rowBytes];
                byte[] srcRow = new byte[rowBytes];
                long dstBase = dstData.Scan0.ToInt64() + (long)targetBounds.X * 4;
                long srcBase = srcData.Scan0.ToInt64();
                int dstStride = dstData.Stride;
                int srcStride = srcData.Stride;
                int opQ16 = (int)Math.Round(opacity * 65536.0);

                for (int y = 0; y < h; y++)
                {
                    IntPtr srcPtr = new IntPtr(srcBase + (long)y * srcStride);
                    Marshal.Copy(srcPtr, srcRow, 0, rowBytes);

                    bool hasAny = false;
                    for (int idx = 3; idx < rowBytes; idx += 4)
                    {
                        if (srcRow[idx] != 0) { hasAny = true; break; }
                    }
                    if (!hasAny) continue;

                    IntPtr dstPtr = new IntPtr(dstBase + (long)(targetBounds.Y + y) * dstStride);
                    Marshal.Copy(dstPtr, dstRow, 0, rowBytes);

                    for (int idx = 0; idx < rowBytes; idx += 4)
                    {
                        byte saByte = srcRow[idx + 3];
                        if (saByte == 0) continue;

                        int a16 = (saByte * opQ16 + 127) / 255;
                        if (a16 <= 0) continue;
                        if (a16 > 65536) a16 = 65536;

                        byte dstAByte = dstRow[idx + 3];
                        if (dstAByte == 255)
                        {
                            dstRow[idx] = (byte)(dstRow[idx] + (((srcRow[idx] - dstRow[idx]) * a16 + 32768) >> 16));
                            dstRow[idx + 1] = (byte)(dstRow[idx + 1] + (((srcRow[idx + 1] - dstRow[idx + 1]) * a16 + 32768) >> 16));
                            dstRow[idx + 2] = (byte)(dstRow[idx + 2] + (((srcRow[idx + 2] - dstRow[idx + 2]) * a16 + 32768) >> 16));
                        }
                        else if (dstAByte == 0)
                        {
                            dstRow[idx] = srcRow[idx];
                            dstRow[idx + 1] = srcRow[idx + 1];
                            dstRow[idx + 2] = srcRow[idx + 2];
                            dstRow[idx + 3] = (byte)((a16 * 255 + 32768) >> 16);
                        }
                        else
                        {
                            double a = a16 * (1.0 / 65536.0);
                            double dstA = dstAByte * (1.0 / 255.0);
                            double invA = 1.0 - a;
                            double outA = a + dstA * invA;
                            double dstWeight = dstA * invA;
                            double invOutA = 1.0 / outA;
                            dstRow[idx] = ClampByte((srcRow[idx] * a + dstRow[idx] * dstWeight) * invOutA);
                            dstRow[idx + 1] = ClampByte((srcRow[idx + 1] * a + dstRow[idx + 1] * dstWeight) * invOutA);
                            dstRow[idx + 2] = ClampByte((srcRow[idx + 2] * a + dstRow[idx + 2] * dstWeight) * invOutA);
                            dstRow[idx + 3] = ClampByte(outA * 255.0);
                        }
                    }

                    Marshal.Copy(dstRow, 0, dstPtr, rowBytes);
                }
            }
            finally
            {
                layer.UnlockBits(srcData);
                target.UnlockBits(dstData);
            }
        }

        private static void RenderStepBadge(Graphics g, AnnotationObject obj)
        {
            Color fillColor = ApplyOpacity(Color.FromArgb(obj.ColorArgb), obj.Opacity);
            Color contrastColor;
            if (obj.HasBackground && (obj.BackgroundArgb != 0 || !string.IsNullOrEmpty(obj.BackgroundHex)))
            {
                contrastColor = ApplyOpacity(Color.FromArgb(obj.BackgroundArgb), obj.Opacity);
            }
            else
            {
                contrastColor = GetContrastingColor(fillColor);
            }

            int fontSize = obj.FontSizePx > 0 ? obj.FontSizePx : 14;
            int diameter = obj.WidthPx >= 12 ? obj.WidthPx : Math.Max(24, fontSize + 10);

            if (obj.HasPointer)
            {
                Point badgeCenter = new Point(obj.X, obj.Y);
                Point pointerTip = new Point(obj.PointerX, obj.PointerY);
                int arrowWidth = Math.Max(2, (int)Math.Round(diameter * 0.12));
                Point shaftEnd;
                Point[] tri = GeometryMath.ComputeArrowTriangle(badgeCenter, pointerTip, arrowWidth, out shaftEnd);
                if (tri.Length == 3)
                {
                    using (Pen shaftPen = new Pen(fillColor, arrowWidth))
                    {
                        shaftPen.StartCap = LineCap.Round;
                        shaftPen.EndCap = LineCap.Flat;
                        g.DrawLine(shaftPen, badgeCenter.X, badgeCenter.Y, shaftEnd.X, shaftEnd.Y);
                    }
                    using (SolidBrush headBrush = new SolidBrush(fillColor))
                    {
                        g.FillPolygon(headBrush, tri);
                    }
                }
            }

            float radius = diameter * 0.5f;
            RectangleF circleRect = new RectangleF(obj.X - radius, obj.Y - radius, diameter, diameter);

            using (SolidBrush fillBrush = new SolidBrush(fillColor))
            {
                g.FillEllipse(fillBrush, circleRect);
            }

            float borderWidth = Math.Max(1.5f, diameter * 0.08f);
            using (Pen borderPen = new Pen(contrastColor, borderWidth))
            {
                g.DrawEllipse(borderPen, circleRect);
            }

            Color textColor = contrastColor;
            if (textColor.R == fillColor.R && textColor.G == fillColor.G && textColor.B == fillColor.B)
            {
                textColor = GetContrastingColor(fillColor);
            }

            int stepNum = obj.StepNumber > 0 ? obj.StepNumber : 1;
            string label = stepNum.ToString(CultureInfo.InvariantCulture);
            int labelFontSize = obj.FontSizePx > 0 ? obj.FontSizePx : Math.Max(10, (int)Math.Round(diameter * 0.5));
            using (Font font = ResolveBadgeFont(obj.FontFamily, labelFontSize))
            using (SolidBrush textBrush = new SolidBrush(textColor))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                sf.FormatFlags = StringFormatFlags.NoWrap;
                g.DrawString(label, font, textBrush, circleRect, sf);
            }
        }

        private static void RenderBlurRegion(Bitmap target, AnnotationObject obj)
        {
            int radius = obj.BlurRadius <= 0 ? 8 : (obj.BlurRadius > 30 ? 30 : obj.BlurRadius);
            Rectangle region = new Rectangle(obj.X, obj.Y, obj.Width, obj.Height);

            if (!obj.HasExplicitOpacity || obj.Opacity >= 1.0)
            {
                ApplyGaussianBlur(target, region, radius);
                return;
            }

            if (obj.Opacity <= 0.0)
            {
                return;
            }

            Rectangle clipped = Rectangle.Intersect(region, new Rectangle(0, 0, target.Width, target.Height));
            if (clipped.Width <= 0 || clipped.Height <= 0)
            {
                return;
            }

            // Copy only the clipped blur sub-region instead of cloning the full desktop bitmap
            using (Bitmap sub = new Bitmap(clipped.Width, clipped.Height, PixelFormat.Format32bppArgb))
            {
                CopySubRect(target, clipped, sub);
                ApplyGaussianBlur(sub, new Rectangle(0, 0, clipped.Width, clipped.Height), radius);
                BlendRegionLockBits(target, sub, clipped, obj.Opacity);
            }
        }

        private static void CopySubRect(Bitmap src, Rectangle srcRegion, Bitmap dst)
        {
            BitmapData sd = src.LockBits(new Rectangle(0, 0, src.Width, src.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            BitmapData dd = dst.LockBits(new Rectangle(0, 0, dst.Width, dst.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                int rowBytes = srcRegion.Width * 4;
                byte[] rowBuf = new byte[rowBytes];
                long sBase = sd.Scan0.ToInt64() + (long)srcRegion.X * 4;
                long dBase = dd.Scan0.ToInt64();
                for (int y = 0; y < srcRegion.Height; y++)
                {
                    Marshal.Copy(new IntPtr(sBase + (long)(srcRegion.Y + y) * sd.Stride), rowBuf, 0, rowBytes);
                    Marshal.Copy(rowBuf, 0, new IntPtr(dBase + (long)y * dd.Stride), rowBytes);
                }
            }
            finally
            {
                dst.UnlockBits(dd);
                src.UnlockBits(sd);
            }
        }

        private static void BlendRegionLockBits(Bitmap target, Bitmap blurredSub, Rectangle region, double opacity)
        {
            Rectangle dstFull = new Rectangle(0, 0, target.Width, target.Height);
            Rectangle srcFull = new Rectangle(0, 0, blurredSub.Width, blurredSub.Height);
            BitmapData dstData = target.LockBits(dstFull, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            BitmapData srcData = blurredSub.LockBits(srcFull, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int w = region.Width;
                int h = region.Height;
                int rowBytes = w * 4;
                byte[] dstRow = new byte[rowBytes];
                byte[] srcRow = new byte[rowBytes];
                int opQ16 = (int)Math.Round(opacity * 65536.0);
                long dstScan0 = dstData.Scan0.ToInt64() + (long)region.X * 4;
                long srcScan0 = srcData.Scan0.ToInt64();

                for (int y = 0; y < h; y++)
                {
                    IntPtr dstPtr = new IntPtr(dstScan0 + (long)(region.Y + y) * dstData.Stride);
                    IntPtr srcPtr = new IntPtr(srcScan0 + (long)y * srcData.Stride);
                    Marshal.Copy(dstPtr, dstRow, 0, rowBytes);
                    Marshal.Copy(srcPtr, srcRow, 0, rowBytes);

                    for (int i = 0; i < rowBytes; i++)
                    {
                        dstRow[i] = (byte)(dstRow[i] + (((srcRow[i] - dstRow[i]) * opQ16 + 32768) >> 16));
                    }

                    Marshal.Copy(dstRow, 0, dstPtr, rowBytes);
                }
            }
            finally
            {
                blurredSub.UnlockBits(srcData);
                target.UnlockBits(dstData);
            }
        }

        private static void FillOpaqueRectLockBits(Bitmap bmp, Rectangle rect, Color opaqueColor)
        {
            if (bmp == null || rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            Rectangle clipped = Rectangle.Intersect(rect, new Rectangle(0, 0, bmp.Width, bmp.Height));
            if (clipped.Width <= 0 || clipped.Height <= 0)
            {
                return;
            }

            Rectangle fullRect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(fullRect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int w = clipped.Width;
                int h = clipped.Height;
                int rowBytes = w * 4;
                byte[] rowBuf = new byte[rowBytes];
                byte b = opaqueColor.B;
                byte g = opaqueColor.G;
                byte r = opaqueColor.R;

                for (int idx = 0; idx < rowBytes; idx += 4)
                {
                    rowBuf[idx] = b;
                    rowBuf[idx + 1] = g;
                    rowBuf[idx + 2] = r;
                    rowBuf[idx + 3] = 255;
                }

                long baseScan0 = data.Scan0.ToInt64();
                long xByteOffset = (long)clipped.X * 4;
                for (int y = 0; y < h; y++)
                {
                    IntPtr rowPtr = new IntPtr(baseScan0 + (long)(clipped.Y + y) * data.Stride + xByteOffset);
                    Marshal.Copy(rowBuf, 0, rowPtr, rowBytes);
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        private static void CopyRegionFromBitmapData(BitmapData data, Rectangle region, byte[] buffer, int rowBytes)
        {
            long baseScan0 = data.Scan0.ToInt64();
            long xByteOffset = (long)region.X * 4;
            for (int y = 0; y < region.Height; y++)
            {
                IntPtr rowPtr = new IntPtr(baseScan0 + (long)(region.Y + y) * data.Stride + xByteOffset);
                Marshal.Copy(rowPtr, buffer, y * rowBytes, rowBytes);
            }
        }

        private static void CopyRegionToBitmapData(BitmapData data, Rectangle region, byte[] buffer, int rowBytes)
        {
            long baseScan0 = data.Scan0.ToInt64();
            long xByteOffset = (long)region.X * 4;
            for (int y = 0; y < region.Height; y++)
            {
                IntPtr rowPtr = new IntPtr(baseScan0 + (long)(region.Y + y) * data.Stride + xByteOffset);
                Marshal.Copy(buffer, y * rowBytes, rowPtr, rowBytes);
            }
        }

        private static byte ClampByte(double val)
        {
            int n = (int)Math.Round(val);
            if (n < 0) return 0;
            if (n > 255) return 255;
            return (byte)n;
        }

        private static Color ApplyOpacity(Color c, double opacity)
        {
            if (opacity >= 1.0)
            {
                return c;
            }
            if (opacity <= 0.0)
            {
                return Color.FromArgb(0, c.R, c.G, c.B);
            }
            int a = (int)Math.Round(c.A * opacity);
            if (a < 0) a = 0;
            if (a > 255) a = 255;
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        private static Color GetContrastingColor(Color bg)
        {
            double lum = 0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B;
            return lum > 160.0 ? Color.FromArgb(bg.A, 0, 0, 0) : Color.FromArgb(bg.A, 255, 255, 255);
        }

        static string cachedBadgeFontFamily;
        static FontStyle cachedBadgeFontStyle;

        private static Font ResolveBadgeFont(string requestedFamily, int fontSizePx)
        {
            float size = fontSizePx < 8 ? 8f : (float)fontSizePx;
            if (!string.IsNullOrEmpty(requestedFamily))
            {
                string trimmed = requestedFamily.Trim();
                if (trimmed.Length > 0)
                {
                    try
                    {
                        using (FontFamily ff = new FontFamily(trimmed))
                        {
                            if (ff.IsStyleAvailable(FontStyle.Bold))
                                return new Font(ff.Name, size, FontStyle.Bold, GraphicsUnit.Pixel);
                            if (ff.IsStyleAvailable(FontStyle.Regular))
                                return new Font(ff.Name, size, FontStyle.Regular, GraphicsUnit.Pixel);
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
            }

            if (cachedBadgeFontFamily == null)
            {
                string[] fallbacks = { "Segoe UI", "DejaVu Sans", "Liberation Sans", "Arial" };
                for (int i = 0; i < fallbacks.Length; i++)
                {
                    try
                    {
                        using (FontFamily ff = new FontFamily(fallbacks[i]))
                        {
                            if (ff.IsStyleAvailable(FontStyle.Bold))
                            {
                                cachedBadgeFontFamily = ff.Name;
                                cachedBadgeFontStyle = FontStyle.Bold;
                                break;
                            }
                            if (ff.IsStyleAvailable(FontStyle.Regular))
                            {
                                cachedBadgeFontFamily = ff.Name;
                                cachedBadgeFontStyle = FontStyle.Regular;
                                break;
                            }
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
                if (cachedBadgeFontFamily == null) cachedBadgeFontFamily = "";
            }

            if (cachedBadgeFontFamily.Length > 0)
            {
                return new Font(cachedBadgeFontFamily, size, cachedBadgeFontStyle, GraphicsUnit.Pixel);
            }
            return CommonRenderer.ResolveFont(requestedFamily, fontSizePx);
        }

        private static void AddUniqueWarning(List<string> warnings, string warning)
        {
            if (warnings == null || string.IsNullOrEmpty(warning))
            {
                return;
            }
            for (int i = 0; i < warnings.Count; i++)
            {
                if (string.Equals(warnings[i], warning, StringComparison.Ordinal))
                {
                    return;
                }
            }
            warnings.Add(warning);
        }

        internal static List<AnnotationObject> OrderObjectsStable(IList<AnnotationObject> objects)
        {
            List<AnnotationObject> result = new List<AnnotationObject>();
            if (objects == null || objects.Count == 0)
            {
                return result;
            }

            bool anyZ = false;
            for (int i = 0; i < objects.Count; i++)
            {
                AnnotationObject item = objects[i];
                if (item != null)
                {
                    result.Add(item);
                    if (item.ZIndex.HasValue)
                    {
                        anyZ = true;
                    }
                }
            }

            if (!anyZ)
            {
                return result;
            }

            List<KeyValuePair<int, AnnotationObject>> indexed = new List<KeyValuePair<int, AnnotationObject>>(result.Count);
            for (int i = 0; i < result.Count; i++)
            {
                indexed.Add(new KeyValuePair<int, AnnotationObject>(i, result[i]));
            }

            indexed.Sort(delegate(KeyValuePair<int, AnnotationObject> a, KeyValuePair<int, AnnotationObject> b)
            {
                int za = a.Value.ZIndex.HasValue ? a.Value.ZIndex.Value : 0;
                int zb = b.Value.ZIndex.HasValue ? b.Value.ZIndex.Value : 0;
                int cmp = za.CompareTo(zb);
                return cmp != 0 ? cmp : a.Key.CompareTo(b.Key);
            });

            List<AnnotationObject> sorted = new List<AnnotationObject>(indexed.Count);
            for (int i = 0; i < indexed.Count; i++)
            {
                sorted.Add(indexed[i].Value);
            }
            return sorted;
        }
    }
}
