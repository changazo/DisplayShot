using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace DisplayShot.Common
{
    public sealed class ImageHeaderInfo
    {
        public string Format { get; set; }
        public string MimeType { get; set; }
        public int WidthPx { get; set; }
        public int HeightPx { get; set; }
        public long FileBytes { get; set; }
        public bool HasAlpha { get; set; }
    }

    public static class ImageFileCodec
    {
        public static bool TryInspectHeader(string path, out ImageHeaderInfo info, out string code, out string error)
        {
            info = null;

            string fullPath;
            if (!PathSafety.TryResolveLocalPath(path, out fullPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            FileInfo fi;
            try
            {
                if (!File.Exists(fullPath))
                {
                    code = ErrorCodes.IO_ERROR;
                    error = "Image file does not exist: " + fullPath;
                    return false;
                }
                fi = new FileInfo(fullPath);
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Unable to inspect image file '" + fullPath + "': " + ex.Message;
                return false;
            }

            long fileBytes = fi.Length;
            if (fileBytes <= 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Image file is empty: " + fullPath;
                return false;
            }

            if (fileBytes > ResourceBudgets.MaxCompressedInputBytes)
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = string.Format(
                    CultureInfo.InvariantCulture,
                    "Image file size {0} bytes exceeds maximum allowed {1} bytes.",
                    fileBytes,
                    ResourceBudgets.MaxCompressedInputBytes);
                return false;
            }

            string format;
            string mimeType;
            int width;
            int height;
            bool hasAlpha;

            try
            {
                using (FileStream fs = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (!TryParseHeaderStream(fs, fileBytes, out format, out mimeType, out width, out height, out hasAlpha, out code, out error))
                    {
                        return false;
                    }
                }
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Unable to read image header '" + fullPath + "': " + ex.Message;
                return false;
            }

            long pixels;
            long decodedBytes;
            string budgetError;
            if (!GeometryMath.TryComputePixelBytes(
                width,
                height,
                4,
                ResourceBudgets.MaxDecodedPixels,
                ResourceBudgets.MaxDecodedBytes,
                out pixels,
                out decodedBytes,
                out budgetError))
            {
                code = ErrorCodes.LIMIT_EXCEEDED;
                error = budgetError;
                return false;
            }

            info = new ImageHeaderInfo();
            info.Format = format;
            info.MimeType = mimeType;
            info.WidthPx = width;
            info.HeightPx = height;
            info.FileBytes = fileBytes;
            info.HasAlpha = hasAlpha;
            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static bool TryLoadBitmapBounded(
            string path,
            out Bitmap bitmap,
            out ImageHeaderInfo header,
            out string code,
            out string error)
        {
            bitmap = null;
            if (!TryInspectHeader(path, out header, out code, out error))
            {
                return false;
            }

            string fullPath;
            if (!PathSafety.TryResolveLocalPath(path, out fullPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            byte[] fileData;
            try
            {
                fileData = File.ReadAllBytes(fullPath);
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Unable to read image file '" + fullPath + "': " + ex.Message;
                return false;
            }

            try
            {
                using (MemoryStream ms = new MemoryStream(fileData))
                using (Image img = Image.FromStream(ms, false, false))
                {
                    long pixels;
                    long decodedBytes;
                    string budgetError;
                    if (!GeometryMath.TryComputePixelBytes(
                        img.Width,
                        img.Height,
                        4,
                        ResourceBudgets.MaxDecodedPixels,
                        ResourceBudgets.MaxDecodedBytes,
                        out pixels,
                        out decodedBytes,
                        out budgetError))
                    {
                        code = ErrorCodes.LIMIT_EXCEEDED;
                        error = budgetError;
                        return false;
                    }

                    Bitmap detached = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
                    try
                    {
                        using (Graphics g = Graphics.FromImage(detached))
                        {
                            g.CompositingMode = CompositingMode.SourceCopy;
                            g.CompositingQuality = CompositingQuality.HighQuality;
                            g.InterpolationMode = InterpolationMode.NearestNeighbor;
                            g.DrawImage(img, new Rectangle(0, 0, img.Width, img.Height), 0, 0, img.Width, img.Height, GraphicsUnit.Pixel);
                        }
                        bitmap = detached;
                        detached = null;
                    }
                    finally
                    {
                        if (detached != null)
                        {
                            detached.Dispose();
                        }
                    }
                }

                code = ErrorCodes.OK;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Image data is corrupt or could not be decoded: " + ex.Message;
                return false;
            }
        }

        public static bool TrySaveBitmapAtomic(
            Bitmap bmp,
            string targetPath,
            string formatOverride,
            int jpegQuality,
            bool allowOverwrite,
            bool stripMetadata,
            string ownership,
            string expiresAtUtc,
            bool redacted,
            int? documentRevision,
            SourceToOutputTransform transform,
            out ArtifactReceipt receipt,
            out string code,
            out string error)
        {
            receipt = null;

            if (bmp == null)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Bitmap cannot be null.";
                return false;
            }

            if (bmp.Width <= 0 || bmp.Height <= 0)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Bitmap dimensions must be positive.";
                return false;
            }

            string fullPath;
            if (!PathSafety.TryResolveLocalPath(targetPath, out fullPath, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            string canonicalFormat;
            string mimeType;
            ImageFormat imageFormat;
            if (!TryResolveOutputFormat(formatOverride, fullPath, out canonicalFormat, out mimeType, out imageFormat, out error))
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                return false;
            }

            int quality = jpegQuality;
            if (quality <= 0)
            {
                quality = 90;
            }
            if (quality < 1 || quality > 100)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "JPEG quality must be between 1 and 100.";
                return false;
            }

            byte[] encodedBytes;
            Bitmap prepared = null;
            try
            {
                bool isOpaqueFormat = string.Equals(canonicalFormat, "jpeg", StringComparison.Ordinal)
                    || string.Equals(canonicalFormat, "bmp", StringComparison.Ordinal);

                if (isOpaqueFormat)
                {
                    prepared = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format24bppRgb);
                    using (Graphics g = Graphics.FromImage(prepared))
                    {
                        g.Clear(Color.White);
                        g.CompositingMode = CompositingMode.SourceOver;
                        g.DrawImage(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel);
                    }
                }
                else if (stripMetadata || bmp.PixelFormat != PixelFormat.Format32bppArgb)
                {
                    prepared = CloneClean32bppArgb(bmp);
                }

                Bitmap sourceToEncode = prepared ?? bmp;

                using (MemoryStream ms = new MemoryStream())
                {
                    if (string.Equals(canonicalFormat, "jpeg", StringComparison.Ordinal))
                    {
                        ImageCodecInfo jpegCodec = FindEncoder(ImageFormat.Jpeg);
                        if (jpegCodec != null)
                        {
                            using (EncoderParameters ep = new EncoderParameters(1))
                            using (EncoderParameter qp = new EncoderParameter(Encoder.Quality, (long)quality))
                            {
                                ep.Param[0] = qp;
                                sourceToEncode.Save(ms, jpegCodec, ep);
                            }
                        }
                        else
                        {
                            sourceToEncode.Save(ms, ImageFormat.Jpeg);
                        }
                    }
                    else
                    {
                        sourceToEncode.Save(ms, imageFormat);
                    }

                    encodedBytes = ms.ToArray();
                }
            }
            catch (Exception ex)
            {
                code = ErrorCodes.IO_ERROR;
                error = "Failed to encode image as '" + canonicalFormat + "': " + ex.Message;
                return false;
            }
            finally
            {
                if (prepared != null)
                {
                    prepared.Dispose();
                }
            }

            if (!PathSafety.AtomicWriteBytes(fullPath, encodedBytes, allowOverwrite, out error))
            {
                code = ErrorCodes.IO_ERROR;
                return false;
            }

            string sha256 = CryptoHash.Sha256Hex(encodedBytes);
            string effectiveOwnership = string.IsNullOrEmpty(ownership) ? "user_export" : ownership;

            receipt = new ArtifactReceipt();
            receipt.ArtifactId = "art_" + Guid.NewGuid().ToString("N").Substring(0, 16);
            receipt.Kind = "image";
            receipt.MimeType = mimeType;
            receipt.Path = fullPath;
            receipt.WidthPx = bmp.Width;
            receipt.HeightPx = bmp.Height;
            receipt.Bytes = encodedBytes.LongLength;
            receipt.Sha256 = sha256;
            receipt.DocumentRevision = documentRevision;
            receipt.Transform = transform ?? SourceToOutputTransform.Identity(bmp.Width, bmp.Height);
            receipt.Ownership = effectiveOwnership;
            receipt.ExpiresAtUtc = expiresAtUtc;
            receipt.DisclosureMode = redacted ? "redacted_derivative" : "metadata_ref";
            receipt.Redacted = redacted;

            code = ErrorCodes.OK;
            error = null;
            return true;
        }

        public static bool TrySamplePixel(Bitmap bmp, int x, int y, out Color color, out string hex, out string rgb, out string error)
        {
            color = Color.Empty;
            hex = null;
            rgb = null;

            if (bmp == null)
            {
                error = "Bitmap cannot be null.";
                return false;
            }

            if (!GeometryMath.TryValidatePointInImage(x, y, bmp.Width, bmp.Height, out error))
            {
                return false;
            }

            color = bmp.GetPixel(x, y);
            hex = string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
            rgb = string.Format(CultureInfo.InvariantCulture, "rgb({0}, {1}, {2})", color.R, color.G, color.B);
            error = null;
            return true;
        }

        public static Bitmap CloneClean32bppArgb(Bitmap source)
        {
            Bitmap clone = new Bitmap(source.Width, source.Height, PixelFormat.Format32bppArgb);
            if (source.PixelFormat == PixelFormat.Format32bppArgb)
            {
                Rectangle rect = new Rectangle(0, 0, source.Width, source.Height);
                BitmapData srcData = source.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                BitmapData dstData = clone.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int rowBytes = source.Width * 4;
                    long srcBase = srcData.Scan0.ToInt64();
                    long dstBase = dstData.Scan0.ToInt64();
                    if (srcData.Stride == rowBytes && dstData.Stride == rowBytes)
                    {
                        int total = rowBytes * source.Height;
                        int chunk = Math.Min(total, 65536);
                        byte[] buf = new byte[chunk];
                        for (int off = 0; off < total; off += chunk)
                        {
                            int n = Math.Min(chunk, total - off);
                            Marshal.Copy(new IntPtr(srcBase + off), buf, 0, n);
                            Marshal.Copy(buf, 0, new IntPtr(dstBase + off), n);
                        }
                    }
                    else
                    {
                        byte[] rowBuf = new byte[rowBytes];
                        for (int y = 0; y < source.Height; y++)
                        {
                            IntPtr srcRow = new IntPtr(srcBase + (long)y * srcData.Stride);
                            IntPtr dstRow = new IntPtr(dstBase + (long)y * dstData.Stride);
                            Marshal.Copy(srcRow, rowBuf, 0, rowBytes);
                            Marshal.Copy(rowBuf, 0, dstRow, rowBytes);
                        }
                    }
                }
                finally
                {
                    source.UnlockBits(srcData);
                    clone.UnlockBits(dstData);
                }
            }
            else
            {
                using (Graphics g = Graphics.FromImage(clone))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.DrawImage(source, new Rectangle(0, 0, source.Width, source.Height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
                }
            }
            return clone;
        }

        private static bool TryResolveOutputFormat(
            string formatOverride,
            string path,
            out string canonicalFormat,
            out string mimeType,
            out ImageFormat imageFormat,
            out string error)
        {
            string raw = formatOverride;
            if (string.IsNullOrEmpty(raw) || raw.Trim().Length == 0)
            {
                string ext = Path.GetExtension(path);
                if (string.IsNullOrEmpty(ext))
                {
                    canonicalFormat = null;
                    mimeType = null;
                    imageFormat = null;
                    error = "Output format could not be determined from extension or formatOverride.";
                    return false;
                }
                raw = ext.TrimStart('.');
            }

            string norm = raw.Trim().ToLowerInvariant();
            if (norm == "png")
            {
                canonicalFormat = "png";
                mimeType = "image/png";
                imageFormat = ImageFormat.Png;
                error = null;
                return true;
            }
            if (norm == "jpg" || norm == "jpeg")
            {
                canonicalFormat = "jpeg";
                mimeType = "image/jpeg";
                imageFormat = ImageFormat.Jpeg;
                error = null;
                return true;
            }
            if (norm == "bmp")
            {
                canonicalFormat = "bmp";
                mimeType = "image/bmp";
                imageFormat = ImageFormat.Bmp;
                error = null;
                return true;
            }
            if (norm == "gif")
            {
                canonicalFormat = "gif";
                mimeType = "image/gif";
                imageFormat = ImageFormat.Gif;
                error = null;
                return true;
            }
            if (norm == "tif" || norm == "tiff")
            {
                canonicalFormat = "tiff";
                mimeType = "image/tiff";
                imageFormat = ImageFormat.Tiff;
                error = null;
                return true;
            }

            canonicalFormat = null;
            mimeType = null;
            imageFormat = null;
            error = "Unsupported image output format '" + raw + "'. Supported formats: png, jpeg, bmp, gif, tiff.";
            return false;
        }

        private static ImageCodecInfo FindEncoder(ImageFormat format)
        {
            ImageCodecInfo[] codecs = ImageCodecInfo.GetImageEncoders();
            for (int i = 0; i < codecs.Length; i++)
            {
                if (codecs[i].FormatID == format.Guid)
                {
                    return codecs[i];
                }
            }
            return null;
        }

        private static bool TryParseHeaderStream(
            Stream stream,
            long fileBytes,
            out string format,
            out string mimeType,
            out int width,
            out int height,
            out bool hasAlpha,
            out string code,
            out string error)
        {
            format = null;
            mimeType = null;
            width = 0;
            height = 0;
            hasAlpha = false;

            byte[] head = new byte[32];
            int headRead = ReadExact(stream, head, 0, head.Length);
            if (headRead < 6)
            {
                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Corrupt or truncated image header.";
                return false;
            }

            // 1. PNG
            if (headRead >= 8
                && head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47
                && head[4] == 0x0D && head[5] == 0x0A && head[6] == 0x1A && head[7] == 0x0A)
            {
                if (headRead < 29)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Truncated PNG IHDR header.";
                    return false;
                }
                uint ihdrLen = ReadUInt32BE(head, 8);
                if (ihdrLen < 13 || head[12] != (byte)'I' || head[13] != (byte)'H' || head[14] != (byte)'D' || head[15] != (byte)'R')
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Invalid PNG IHDR chunk.";
                    return false;
                }

                uint w = ReadUInt32BE(head, 16);
                uint h = ReadUInt32BE(head, 20);
                if (w == 0 || h == 0 || w > int.MaxValue || h > int.MaxValue)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Invalid PNG dimensions.";
                    return false;
                }

                byte colorType = head[25];
                format = "png";
                mimeType = "image/png";
                width = (int)w;
                height = (int)h;
                hasAlpha = (colorType == 4 || colorType == 6);
                code = ErrorCodes.OK;
                error = null;
                return true;
            }

            // 2. GIF (GIF87a / GIF89a)
            if (headRead >= 10
                && head[0] == (byte)'G' && head[1] == (byte)'I' && head[2] == (byte)'F'
                && head[3] == (byte)'8' && (head[4] == (byte)'7' || head[4] == (byte)'9') && head[5] == (byte)'a')
            {
                int w = ReadUInt16LE(head, 6);
                int h = ReadUInt16LE(head, 8);
                if (w <= 0 || h <= 0)
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    error = "Invalid GIF dimensions.";
                    return false;
                }
                format = "gif";
                mimeType = "image/gif";
                width = w;
                height = h;
                hasAlpha = true;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }

            // 3. BMP (BM)
            if (headRead >= 26 && head[0] == (byte)'B' && head[1] == (byte)'M')
            {
                uint dibSize = ReadUInt32LE(head, 14);
                if (dibSize == 12)
                {
                    int w = ReadUInt16LE(head, 18);
                    int h = ReadUInt16LE(head, 20);
                    if (w <= 0 || h <= 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "Invalid BMP COREHEADER dimensions.";
                        return false;
                    }
                    int bpp = ReadUInt16LE(head, 24);
                    format = "bmp";
                    mimeType = "image/bmp";
                    width = w;
                    height = h;
                    hasAlpha = (bpp == 32);
                    code = ErrorCodes.OK;
                    error = null;
                    return true;
                }
                if (dibSize >= 40 && headRead >= 30)
                {
                    int w = unchecked((int)ReadUInt32LE(head, 18));
                    int rawH = unchecked((int)ReadUInt32LE(head, 22));
                    if (rawH == int.MinValue)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "Invalid BMP height.";
                        return false;
                    }
                    int h = rawH < 0 ? -rawH : rawH;
                    if (w <= 0 || h <= 0)
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        error = "Invalid BMP INFOHEADER dimensions.";
                        return false;
                    }
                    int bpp = ReadUInt16LE(head, 28);
                    format = "bmp";
                    mimeType = "image/bmp";
                    width = w;
                    height = h;
                    hasAlpha = (bpp == 32);
                    code = ErrorCodes.OK;
                    error = null;
                    return true;
                }

                code = ErrorCodes.INVALID_ARGUMENT;
                error = "Corrupt or truncated BMP DIB header.";
                return false;
            }

            // 4. JPEG (FF D8)
            if (head[0] == 0xFF && head[1] == 0xD8)
            {
                stream.Position = 2;
                if (!TryParseJpegSof(stream, out width, out height, out error))
                {
                    code = ErrorCodes.INVALID_ARGUMENT;
                    return false;
                }
                format = "jpeg";
                mimeType = "image/jpeg";
                hasAlpha = false;
                code = ErrorCodes.OK;
                error = null;
                return true;
            }

            // 5. TIFF (II 42 or MM 42)
            if (headRead >= 8 && ((head[0] == 0x49 && head[1] == 0x49) || (head[0] == 0x4D && head[1] == 0x4D)))
            {
                bool littleEndian = (head[0] == 0x49);
                ushort magic = littleEndian ? ReadUInt16LE(head, 2) : ReadUInt16BE(head, 2);
                if (magic == 42)
                {
                    uint ifdOffset = littleEndian ? ReadUInt32LE(head, 4) : ReadUInt32BE(head, 4);
                    if (!TryParseTiffIfd(stream, fileBytes, littleEndian, ifdOffset, out width, out height, out error))
                    {
                        code = ErrorCodes.INVALID_ARGUMENT;
                        return false;
                    }
                    format = "tiff";
                    mimeType = "image/tiff";
                    hasAlpha = true;
                    code = ErrorCodes.OK;
                    error = null;
                    return true;
                }
            }

            code = ErrorCodes.INVALID_ARGUMENT;
            error = "Unrecognized or corrupt image file header.";
            return false;
        }

        private static bool TryParseJpegSof(Stream stream, out int width, out int height, out string error)
        {
            width = 0;
            height = 0;

            while (true)
            {
                int b = stream.ReadByte();
                if (b < 0)
                {
                    error = "Truncated JPEG stream before SOF marker.";
                    return false;
                }

                if (b != 0xFF)
                {
                    continue;
                }

                int marker;
                do
                {
                    marker = stream.ReadByte();
                    if (marker < 0)
                    {
                        error = "Truncated JPEG marker.";
                        return false;
                    }
                }
                while (marker == 0xFF);

                if (marker == 0x00 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD8))
                {
                    continue;
                }
                if (marker == 0xD9 || marker == 0xDA) // EOI or SOS before SOF
                {
                    error = "JPEG stream missing SOF frame dimensions.";
                    return false;
                }

                byte[] lenBuf = new byte[2];
                if (ReadExact(stream, lenBuf, 0, 2) != 2)
                {
                    error = "Truncated JPEG segment length.";
                    return false;
                }
                int segLen = ReadUInt16BE(lenBuf, 0);
                if (segLen < 2)
                {
                    error = "Invalid JPEG segment length.";
                    return false;
                }

                bool isSof = (marker >= 0xC0 && marker <= 0xC3)
                    || (marker >= 0xC5 && marker <= 0xC7)
                    || (marker >= 0xC9 && marker <= 0xCB)
                    || (marker >= 0xCD && marker <= 0xCF);

                if (isSof)
                {
                    if (segLen < 7)
                    {
                        error = "Truncated JPEG SOF segment.";
                        return false;
                    }
                    byte[] sof = new byte[5];
                    if (ReadExact(stream, sof, 0, 5) != 5)
                    {
                        error = "Truncated JPEG SOF payload.";
                        return false;
                    }
                    height = ReadUInt16BE(sof, 1);
                    width = ReadUInt16BE(sof, 3);
                    if (width <= 0 || height <= 0)
                    {
                        error = "Invalid JPEG SOF dimensions.";
                        return false;
                    }
                    error = null;
                    return true;
                }

                long skip = segLen - 2;
                if (stream.Position + skip > stream.Length)
                {
                    error = "Truncated JPEG segment payload.";
                    return false;
                }
                stream.Position += skip;
            }
        }

        private static bool TryParseTiffIfd(
            Stream stream,
            long fileBytes,
            bool littleEndian,
            uint ifdOffset,
            out int width,
            out int height,
            out string error)
        {
            width = 0;
            height = 0;

            if (ifdOffset < 8 || (long)ifdOffset + 2 > fileBytes)
            {
                error = "Invalid TIFF IFD offset.";
                return false;
            }

            stream.Position = ifdOffset;
            byte[] countBuf = new byte[2];
            if (ReadExact(stream, countBuf, 0, 2) != 2)
            {
                error = "Truncated TIFF IFD entry count.";
                return false;
            }

            int entryCount = littleEndian ? ReadUInt16LE(countBuf, 0) : ReadUInt16BE(countBuf, 0);
            if ((long)ifdOffset + 2 + (long)entryCount * 12 > fileBytes)
            {
                error = "Truncated TIFF IFD table.";
                return false;
            }

            byte[] entry = new byte[12];
            bool gotWidth = false;
            bool gotHeight = false;

            for (int i = 0; i < entryCount; i++)
            {
                if (ReadExact(stream, entry, 0, 12) != 12)
                {
                    error = "Truncated TIFF IFD entry.";
                    return false;
                }

                ushort tag = littleEndian ? ReadUInt16LE(entry, 0) : ReadUInt16BE(entry, 0);
                ushort type = littleEndian ? ReadUInt16LE(entry, 2) : ReadUInt16BE(entry, 2);
                uint count = littleEndian ? ReadUInt32LE(entry, 4) : ReadUInt32BE(entry, 4);

                if ((tag == 256 || tag == 257) && count >= 1)
                {
                    long val = 0;
                    if (type == 3) // SHORT
                    {
                        val = littleEndian ? ReadUInt16LE(entry, 8) : ReadUInt16BE(entry, 8);
                    }
                    else if (type == 4) // LONG
                    {
                        val = littleEndian ? ReadUInt32LE(entry, 8) : ReadUInt32BE(entry, 8);
                    }
                    else
                    {
                        continue;
                    }

                    if (val <= 0 || val > int.MaxValue)
                    {
                        error = "Invalid TIFF dimension value.";
                        return false;
                    }

                    if (tag == 256)
                    {
                        width = (int)val;
                        gotWidth = true;
                    }
                    else
                    {
                        height = (int)val;
                        gotHeight = true;
                    }

                    if (gotWidth && gotHeight)
                    {
                        error = null;
                        return true;
                    }
                }
            }

            error = "TIFF IFD missing ImageWidth or ImageLength tags.";
            return false;
        }

        private static int ReadExact(Stream stream, byte[] buffer, int offset, int count)
        {
            int total = 0;
            while (total < count)
            {
                int read = stream.Read(buffer, offset + total, count - total);
                if (read <= 0)
                {
                    break;
                }
                total += read;
            }
            return total;
        }

        private static ushort ReadUInt16LE(byte[] buf, int idx)
        {
            return (ushort)(buf[idx] | (buf[idx + 1] << 8));
        }

        private static ushort ReadUInt16BE(byte[] buf, int idx)
        {
            return (ushort)((buf[idx] << 8) | buf[idx + 1]);
        }

        private static uint ReadUInt32LE(byte[] buf, int idx)
        {
            return (uint)(buf[idx]
                | (buf[idx + 1] << 8)
                | (buf[idx + 2] << 16)
                | (buf[idx + 3] << 24));
        }

        private static uint ReadUInt32BE(byte[] buf, int idx)
        {
            return (uint)((buf[idx] << 24)
                | (buf[idx + 1] << 16)
                | (buf[idx + 2] << 8)
                | buf[idx + 3]);
        }
    }
}
