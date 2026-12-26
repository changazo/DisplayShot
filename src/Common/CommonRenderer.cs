using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace DisplayShot.Common
{
    public static class CommonRenderer
    {
        public static Bitmap RenderBasicPlan(Bitmap source, AnnotationPlan plan, out SourceToOutputTransform transform)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            if (plan == null)
            {
                throw new ArgumentNullException("plan");
            }

            Bitmap result = ImageFileCodec.CloneClean32bppArgb(source);
            try
            {
                using (Graphics g = Graphics.FromImage(result))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

                    List<AnnotationObject> ordered = OrderObjectsStable(plan.Objects);
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        RenderBasicObject(result, g, ordered[i]);
                    }
                }

                transform = SourceToOutputTransform.Identity(source.Width, source.Height);
                Bitmap ret = result;
                result = null;
                return ret;
            }
            finally
            {
                if (result != null)
                {
                    result.Dispose();
                }
            }
        }

        public static void RenderBasicObject(Bitmap target, Graphics g, AnnotationObject obj)
        {
            if (target == null)
            {
                throw new ArgumentNullException("target");
            }
            if (g == null)
            {
                throw new ArgumentNullException("g");
            }
            if (obj == null)
            {
                throw new ArgumentNullException("obj");
            }

            Color color = ApplyOpacity(Color.FromArgb(obj.ColorArgb), obj.Opacity);

            switch (obj.Kind)
            {
                case AnnotationKind.Rectangle:
                    using (Pen pen = new Pen(color, obj.WidthPx))
                    {
                        pen.LineJoin = LineJoin.Miter;
                        g.DrawRectangle(pen, obj.X, obj.Y, obj.Width, obj.Height);
                    }
                    break;

                case AnnotationKind.Oval:
                    using (Pen pen = new Pen(color, obj.WidthPx))
                    {
                        g.DrawEllipse(pen, obj.X, obj.Y, obj.Width, obj.Height);
                    }
                    break;

                case AnnotationKind.Line:
                    using (Pen pen = new Pen(color, obj.WidthPx))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLine(pen, obj.X1, obj.Y1, obj.X2, obj.Y2);
                    }
                    break;

                case AnnotationKind.Arrow:
                {
                    Point a = new Point(obj.X1, obj.Y1);
                    Point b = new Point(obj.X2, obj.Y2);
                    Point shaftEnd;
                    Point[] tri = GeometryMath.ComputeArrowTriangle(a, b, obj.WidthPx, out shaftEnd);
                    if (tri.Length == 3)
                    {
                        using (Pen pen = new Pen(color, obj.WidthPx))
                        {
                            pen.StartCap = LineCap.Round;
                            pen.EndCap = LineCap.Flat;
                            g.DrawLine(pen, a.X, a.Y, shaftEnd.X, shaftEnd.Y);
                        }
                        using (SolidBrush brush = new SolidBrush(color))
                        {
                            g.FillPolygon(brush, tri);
                        }
                    }
                    else
                    {
                        using (SolidBrush brush = new SolidBrush(color))
                        {
                            float r = obj.WidthPx * 0.5f;
                            g.FillEllipse(brush, a.X - r, a.Y - r, obj.WidthPx, obj.WidthPx);
                        }
                    }
                    break;
                }

                case AnnotationKind.Brush:
                    using (Pen pen = new Pen(color, obj.WidthPx))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        pen.LineJoin = LineJoin.Round;

                        if (obj.Points != null && obj.Points.Count >= 2)
                        {
                            g.DrawLines(pen, obj.Points.ToArray());
                        }
                        if (obj.Segments != null)
                        {
                            for (int i = 0; i < obj.Segments.Count; i++)
                            {
                                List<Point> seg = obj.Segments[i];
                                if (seg != null && seg.Count >= 2)
                                {
                                    g.DrawLines(pen, seg.ToArray());
                                }
                            }
                        }
                    }
                    break;

                case AnnotationKind.Text:
                    using (Font font = ResolveFont(obj.FontFamily, obj.FontSizePx))
                    {
                        string text = obj.Text ?? "";
                        if (obj.HasBackground)
                        {
                            Color bgColor = ApplyOpacity(Color.FromArgb(obj.BackgroundArgb), obj.Opacity);
                            SizeF measured = obj.HasTextBoxSize && obj.Width > 0 && obj.Height > 0
                                ? new SizeF(obj.Width, obj.Height)
                                : g.MeasureString(text, font);
                            float padX = 6f;
                            float padY = 3f;
                            using (SolidBrush bgBrush = new SolidBrush(bgColor))
                            {
                                g.FillRectangle(bgBrush, obj.X, obj.Y, measured.Width + padX * 2f, measured.Height + padY * 2f);
                            }
                            using (SolidBrush fgBrush = new SolidBrush(color))
                            {
                                g.DrawString(text, font, fgBrush, new PointF(obj.X + padX, obj.Y + padY));
                            }
                        }
                        else
                        {
                            using (SolidBrush fgBrush = new SolidBrush(color))
                            {
                                if (obj.HasTextBoxSize && obj.Width > 0 && obj.Height > 0)
                                {
                                    g.DrawString(text, font, fgBrush, new RectangleF(obj.X, obj.Y, obj.Width, obj.Height));
                                }
                                else
                                {
                                    g.DrawString(text, font, fgBrush, new PointF(obj.X, obj.Y));
                                }
                            }
                        }
                    }
                    break;

                case AnnotationKind.Pixelate:
                    g.Flush();
                    ApplyPixelate(target, new Rectangle(obj.X, obj.Y, obj.Width, obj.Height), obj.BlockSize > 0 ? obj.BlockSize : 10);
                    break;

                default:
                    throw new NotSupportedException("CommonRenderer does not support Eccentric-only kind '" + AnnotationKindHelper.ToWireString(obj.Kind) + "'.");
            }
        }

        static string cachedDefaultFontFamily;

        public static void ApplyPixelate(Bitmap bmp, Rectangle rect, int blockSize)
        {
            if (bmp == null)
            {
                return;
            }

            Rectangle clipped = Rectangle.Intersect(rect, new Rectangle(0, 0, bmp.Width, bmp.Height));
            if (clipped.Width <= 0 || clipped.Height <= 0)
            {
                return;
            }

            int bs = blockSize < 2 ? 2 : blockSize;
            Rectangle fullRect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData data = bmp.LockBits(fullRect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int w = clipped.Width;
                int h = clipped.Height;
                int rowBytes = w * 4;
                int stripRows = Math.Min(bs, h);
                byte[] strip = new byte[rowBytes * stripRows];
                long baseScan0 = data.Scan0.ToInt64();
                long xByteOffset = (long)clipped.X * 4;
                int stride = data.Stride;
                bool useIntSum = bs <= 256;

                for (int by = 0; by < h; by += bs)
                {
                    int bh = Math.Min(bs, h - by);
                    for (int dy = 0; dy < bh; dy++)
                    {
                        IntPtr rowPtr = new IntPtr(baseScan0 + (long)(clipped.Y + by + dy) * stride + xByteOffset);
                        Marshal.Copy(rowPtr, strip, dy * rowBytes, rowBytes);
                    }

                    for (int bx = 0; bx < w; bx += bs)
                    {
                        int bw = Math.Min(bs, w - bx);
                        byte avgB, avgG, avgR, avgA;

                        if (useIntSum)
                        {
                            int sumB = 0, sumG = 0, sumR = 0, sumA = 0;
                            int count = bw * bh;
                            int half = count >> 1;
                            for (int dy = 0; dy < bh; dy++)
                            {
                                int idx = dy * rowBytes + bx * 4;
                                int end = idx + bw * 4;
                                for (; idx < end; idx += 4)
                                {
                                    sumB += strip[idx];
                                    sumG += strip[idx + 1];
                                    sumR += strip[idx + 2];
                                    sumA += strip[idx + 3];
                                }
                            }
                            avgB = (byte)((sumB + half) / count);
                            avgG = (byte)((sumG + half) / count);
                            avgR = (byte)((sumR + half) / count);
                            avgA = (byte)((sumA + half) / count);
                        }
                        else
                        {
                            long sumB = 0, sumG = 0, sumR = 0, sumA = 0;
                            long count = (long)bw * (long)bh;
                            long half = count >> 1;
                            for (int dy = 0; dy < bh; dy++)
                            {
                                int idx = dy * rowBytes + bx * 4;
                                int end = idx + bw * 4;
                                for (; idx < end; idx += 4)
                                {
                                    sumB += strip[idx];
                                    sumG += strip[idx + 1];
                                    sumR += strip[idx + 2];
                                    sumA += strip[idx + 3];
                                }
                            }
                            avgB = (byte)((sumB + half) / count);
                            avgG = (byte)((sumG + half) / count);
                            avgR = (byte)((sumR + half) / count);
                            avgA = (byte)((sumA + half) / count);
                        }

                        for (int dy = 0; dy < bh; dy++)
                        {
                            int idx = dy * rowBytes + bx * 4;
                            int end = idx + bw * 4;
                            for (; idx < end; idx += 4)
                            {
                                strip[idx] = avgB;
                                strip[idx + 1] = avgG;
                                strip[idx + 2] = avgR;
                                strip[idx + 3] = avgA;
                            }
                        }
                    }

                    for (int dy = 0; dy < bh; dy++)
                    {
                        IntPtr rowPtr = new IntPtr(baseScan0 + (long)(clipped.Y + by + dy) * stride + xByteOffset);
                        Marshal.Copy(strip, dy * rowBytes, rowPtr, rowBytes);
                    }
                }
            }
            finally
            {
                bmp.UnlockBits(data);
            }
        }

        public static Font ResolveFont(string requestedFamily, int fontSizePx)
        {
            float size = fontSizePx < 6 ? 6f : (float)fontSizePx;
            if (!string.IsNullOrEmpty(requestedFamily))
            {
                string trimmed = requestedFamily.Trim();
                if (trimmed.Length > 0)
                {
                    try
                    {
                        using (FontFamily ff = new FontFamily(trimmed))
                        {
                            if (ff.IsStyleAvailable(FontStyle.Regular))
                            {
                                return new Font(ff.Name, size, FontStyle.Regular, GraphicsUnit.Pixel);
                            }
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
            }

            if (cachedDefaultFontFamily == null)
            {
                string[] fallbacks = { "Segoe UI", "DejaVu Sans", "Liberation Sans", "Arial" };
                for (int i = 0; i < fallbacks.Length; i++)
                {
                    try
                    {
                        using (FontFamily ff = new FontFamily(fallbacks[i]))
                        {
                            if (ff.IsStyleAvailable(FontStyle.Regular))
                            {
                                cachedDefaultFontFamily = ff.Name;
                                break;
                            }
                        }
                    }
                    catch (Exception)
                    {
                    }
                }
                if (cachedDefaultFontFamily == null) cachedDefaultFontFamily = "";
            }

            if (cachedDefaultFontFamily.Length > 0)
            {
                return new Font(cachedDefaultFontFamily, size, FontStyle.Regular, GraphicsUnit.Pixel);
            }
            return new Font(FontFamily.GenericSansSerif, size, FontStyle.Regular, GraphicsUnit.Pixel);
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

        private static List<AnnotationObject> OrderObjectsStable(List<AnnotationObject> objects)
        {
            if (objects == null)
            {
                return new List<AnnotationObject>();
            }
            bool anyZ = false;
            for (int i = 0; i < objects.Count; i++)
            {
                if (objects[i] != null && objects[i].ZIndex.HasValue)
                {
                    anyZ = true;
                    break;
                }
            }
            if (!anyZ)
            {
                return objects;
            }

            List<KeyValuePair<int, AnnotationObject>> indexed = new List<KeyValuePair<int, AnnotationObject>>(objects.Count);
            for (int i = 0; i < objects.Count; i++)
            {
                if (objects[i] != null)
                {
                    indexed.Add(new KeyValuePair<int, AnnotationObject>(i, objects[i]));
                }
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
