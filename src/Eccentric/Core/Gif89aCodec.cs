using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace DisplayShot.Eccentric.Core
{
    public sealed class AnimatedFrame : IDisposable
    {
        public Bitmap Image;
        public int DelayMs;

        public void Dispose()
        {
            if (Image != null) { Image.Dispose(); Image = null; }
        }
    }

    /// <summary>
    /// Zero-dependency, pure managed MIT GIF89a animated encoder and frame decoder (REC-01, REC-05).
    /// Uses a fixed 256-color 6x6x6 RGB + 40-step grayscale global palette and standards-compliant
    /// variable-width LZW compression so GIF recording and trimming work offline on every host
    /// with zero external codecs.
    /// </summary>
    public static class Gif89aCodec
    {
        static readonly byte[] GlobalPalette = BuildPalette256();
        static readonly byte[] CubeLut = BuildCubeLut();
        static readonly byte[] GrayLut = BuildGrayLut();

        static byte[] BuildCubeLut()
        {
            byte[] lut = new byte[256];
            for (int i = 0; i < 256; i++)
                lut[i] = (byte)((i * 5 + 127) / 255);
            return lut;
        }

        static byte[] BuildGrayLut()
        {
            byte[] lut = new byte[256 * 3 + 1];
            for (int sum = 0; sum < lut.Length; sum++)
            {
                int gray = sum / 3;
                lut[sum] = (byte)(216 + (gray * 39 + 127) / 255);
            }
            return lut;
        }

        static byte[] BuildPalette256()
        {
            byte[] pal = new byte[256 * 3];
            int idx = 0;
            // 0..215: 6x6x6 RGB cube
            for (int r = 0; r < 6; r++)
                for (int g = 0; g < 6; g++)
                    for (int b = 0; b < 6; b++)
                    {
                        pal[idx++] = (byte)(r * 51);
                        pal[idx++] = (byte)(g * 51);
                        pal[idx++] = (byte)(b * 51);
                    }
            // 216..255: 40 grayscale levels for smoother UI text/borders
            for (int i = 0; i < 40; i++)
            {
                byte v = (byte)Math.Round(i * 255.0 / 39.0);
                pal[idx++] = v;
                pal[idx++] = v;
                pal[idx++] = v;
            }
            return pal;
        }

        static byte QuantizePixel(byte r, byte g, byte b)
        {
            // Check near-grayscale first for crisp UI text/chrome
            int maxC = r >= g ? (r >= b ? r : b) : (g >= b ? g : b);
            int minC = r <= g ? (r <= b ? r : b) : (g <= b ? g : b);
            if (maxC - minC <= 10)
                return GrayLut[r + g + b];
            return (byte)(CubeLut[r] * 36 + CubeLut[g] * 6 + CubeLut[b]);
        }

        public static byte[] Encode(IList<AnimatedFrame> frames, bool loopForever)
        {
            if (frames == null || frames.Count == 0)
                throw new ArgumentException("At least one frame is required to encode GIF89a.");

            int w = frames[0].Image.Width;
            int h = frames[0].Image.Height;
            if (w <= 0 || h <= 0 || w > 65535 || h > 65535)
                throw new ArgumentException("Invalid GIF dimensions.");

            using (MemoryStream ms = new MemoryStream(Math.Max(4096, w * h)))
            {
                // Header: GIF89a
                ms.Write(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' }, 0, 6);

                // Logical Screen Descriptor
                WriteUInt16(ms, (ushort)w);
                WriteUInt16(ms, (ushort)h);
                ms.WriteByte(0xF7); // Global Color Table Flag=1, Color Res=7, Sort=0, Size=7 (256 colors)
                ms.WriteByte(0);    // Background Color Index
                ms.WriteByte(0);    // Pixel Aspect Ratio

                // Global Color Table (768 bytes)
                ms.Write(GlobalPalette, 0, GlobalPalette.Length);

                // NETSCAPE2.0 looping extension
                if (loopForever)
                {
                    ms.Write(new byte[]
                    {
                        0x21, 0xFF, 0x0B,
                        (byte)'N', (byte)'E', (byte)'T', (byte)'S', (byte)'C', (byte)'A', (byte)'P', (byte)'E',
                        (byte)'2', (byte)'.', (byte)'0',
                        0x03, 0x01, 0x00, 0x00, 0x00
                    }, 0, 19);
                }

                byte[] indices = new byte[w * h];
                byte[] rawBuf = null;
                const int TableSize = 8192;
                int[] lzwKeys = new int[TableSize];
                short[] lzwCodes = new short[TableSize];
                int[] lzwGen = new int[TableSize];
                int genCounter = 0;

                for (int f = 0; f < frames.Count; f++)
                {
                    AnimatedFrame af = frames[f];
                    if (af == null || af.Image == null) continue;
                    int delayCs = Math.Max(2, (int)Math.Round(af.DelayMs / 10.0));
                    if (delayCs > 65535) delayCs = 65535;

                    // Graphic Control Extension
                    ms.WriteByte(0x21);
                    ms.WriteByte(0xF9);
                    ms.WriteByte(0x04);
                    ms.WriteByte(0x04); // disposal = do not dispose
                    WriteUInt16(ms, (ushort)delayCs);
                    ms.WriteByte(0x00); // transparent color index (unused)
                    ms.WriteByte(0x00);

                    // Image Descriptor
                    ms.WriteByte(0x2C);
                    WriteUInt16(ms, 0);
                    WriteUInt16(ms, 0);
                    WriteUInt16(ms, (ushort)w);
                    WriteUInt16(ms, (ushort)h);
                    ms.WriteByte(0x00); // No local color table

                    ExtractIndices(af.Image, w, h, indices, ref rawBuf);
                    WriteLzwImageData(ms, indices, 8, lzwKeys, lzwCodes, lzwGen, ref genCounter);
                }

                // GIF Trailer
                ms.WriteByte(0x3B);
                return ms.ToArray();
            }
        }

        public static List<AnimatedFrame> DecodeFrames(string gifPath, int maxFrames)
        {
            List<AnimatedFrame> list = new List<AnimatedFrame>();
            byte[] fileBytes = File.ReadAllBytes(gifPath);
            using (MemoryStream ms = new MemoryStream(fileBytes))
            using (Image img = Image.FromStream(ms))
            {
                FrameDimension dim = new FrameDimension(img.FrameDimensionsList[0]);
                int count = img.GetFrameCount(dim);
                if (count > maxFrames) count = maxFrames;

                int[] delaysMs = ReadFrameDelaysMs(img, count);
                for (int i = 0; i < count; i++)
                {
                    img.SelectActiveFrame(dim, i);
                    Bitmap clone = new Bitmap(img.Width, img.Height, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(clone))
                        g.DrawImage(img, 0, 0, img.Width, img.Height);
                    AnimatedFrame af = new AnimatedFrame();
                    af.Image = clone;
                    af.DelayMs = delaysMs[i];
                    list.Add(af);
                }
            }
            return list;
        }

        static int[] ReadFrameDelaysMs(Image img, int count)
        {
            int[] res = new int[count];
            for (int i = 0; i < count; i++) res[i] = 100;
            try
            {
                PropertyItem pi = img.GetPropertyItem(0x5100); // PropertyTagFrameDelay
                if (pi != null && pi.Value != null)
                {
                    for (int i = 0; i < count && (i * 4 + 3) < pi.Value.Length; i++)
                    {
                        int cs = BitConverter.ToInt32(pi.Value, i * 4);
                        res[i] = Math.Max(20, cs * 10);
                    }
                }
            }
            catch { }
            return res;
        }

        static void ExtractIndices(Bitmap src, int targetW, int targetH, byte[] indices, ref byte[] rawBuf)
        {
            Bitmap bmp = (src.Width == targetW && src.Height == targetH && src.PixelFormat == PixelFormat.Format32bppArgb)
                ? src
                : ResizeToArgb(src, targetW, targetH);
            try
            {
                BitmapData bd = bmp.LockBits(new Rectangle(0, 0, targetW, targetH), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int stride = Math.Abs(bd.Stride);
                    int needed = stride * targetH;
                    if (rawBuf == null || rawBuf.Length < needed) rawBuf = new byte[needed];
                    byte[] raw = rawBuf;
                    Marshal.Copy(bd.Scan0, raw, 0, needed);
                    byte[] cube = CubeLut;
                    byte[] gray = GrayLut;
                    int p = 0;
                    for (int y = 0; y < targetH; y++)
                    {
                        int ix = y * stride;
                        int end = ix + targetW * 4;
                        for (; ix < end; ix += 4)
                        {
                            byte b = raw[ix];
                            byte g = raw[ix + 1];
                            byte r = raw[ix + 2];
                            int maxC = r >= g ? (r >= b ? r : b) : (g >= b ? g : b);
                            int minC = r <= g ? (r <= b ? r : b) : (g <= b ? g : b);
                            indices[p++] = (maxC - minC <= 10)
                                ? gray[r + g + b]
                                : (byte)(cube[r] * 36 + cube[g] * 6 + cube[b]);
                        }
                    }
                }
                finally { bmp.UnlockBits(bd); }
            }
            finally
            {
                if (!object.ReferenceEquals(bmp, src)) bmp.Dispose();
            }
        }

        static Bitmap ResizeToArgb(Bitmap src, int w, int h)
        {
            Bitmap dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(dst))
                g.DrawImage(src, 0, 0, w, h);
            return dst;
        }

        static void WriteLzwImageData(Stream dst, byte[] indices, int minCodeSize, int[] keys, short[] codes, int[] gen, ref int genCounter)
        {
            dst.WriteByte((byte)minCodeSize);
            int clearCode = 1 << minCodeSize;
            int eoiCode = clearCode + 1;
            int nextCode = eoiCode + 1;
            int codeSize = minCodeSize + 1;
            int codeLimit = 1 << codeSize;

            const int TableMask = 8191;
            if (++genCounter == int.MaxValue)
            {
                Array.Clear(gen, 0, gen.Length);
                genCounter = 1;
            }
            int curGen = genCounter;

            BitSubBlockWriter writer = new BitSubBlockWriter(dst);
            writer.WriteBits(clearCode, codeSize);

            int len = indices.Length;
            if (len > 0)
            {
                int prefix = indices[0];
                for (int i = 1; i < len; i++)
                {
                    int k = indices[i];
                    int combined = (prefix << 8) | k;
                    int slot = (int)(((uint)combined * 2654435761u) >> 19) & TableMask;
                    int found = -1;
                    while (gen[slot] == curGen)
                    {
                        if (keys[slot] == combined) { found = codes[slot]; break; }
                        slot = (slot + 1) & TableMask;
                    }

                    if (found >= 0)
                    {
                        prefix = found;
                    }
                    else
                    {
                        writer.WriteBits(prefix, codeSize);
                        if (nextCode < 4096)
                        {
                            gen[slot] = curGen;
                            keys[slot] = combined;
                            codes[slot] = (short)nextCode;
                            if (nextCode == codeLimit && codeSize < 12)
                            {
                                codeSize++;
                                codeLimit <<= 1;
                            }
                            nextCode++;
                        }
                        else
                        {
                            writer.WriteBits(clearCode, codeSize);
                            if (++genCounter == int.MaxValue)
                            {
                                Array.Clear(gen, 0, gen.Length);
                                genCounter = 1;
                            }
                            curGen = genCounter;
                            nextCode = eoiCode + 1;
                            codeSize = minCodeSize + 1;
                            codeLimit = 1 << codeSize;
                        }
                        prefix = k;
                    }
                }
                writer.WriteBits(prefix, codeSize);
            }

            writer.WriteBits(eoiCode, codeSize);
            writer.Flush();
            dst.WriteByte(0x00); // Block terminator
        }

        sealed class BitSubBlockWriter
        {
            readonly Stream dst;
            readonly byte[] block = new byte[255];
            int blockLen;
            int bitBuf;
            int bitCount;

            public BitSubBlockWriter(Stream dst) { this.dst = dst; }

            public void WriteBits(int code, int numBits)
            {
                bitBuf |= (code << bitCount);
                bitCount += numBits;
                while (bitCount >= 8)
                {
                    EmitByte((byte)(bitBuf & 0xFF));
                    bitBuf >>= 8;
                    bitCount -= 8;
                }
            }

            public void Flush()
            {
                if (bitCount > 0)
                {
                    EmitByte((byte)(bitBuf & 0xFF));
                    bitBuf = 0;
                    bitCount = 0;
                }
                if (blockLen > 0)
                {
                    dst.WriteByte((byte)blockLen);
                    dst.Write(block, 0, blockLen);
                    blockLen = 0;
                }
            }

            void EmitByte(byte b)
            {
                block[blockLen++] = b;
                if (blockLen == 255)
                {
                    dst.WriteByte(255);
                    dst.Write(block, 0, 255);
                    blockLen = 0;
                }
            }
        }

        static void WriteUInt16(Stream s, ushort v)
        {
            s.WriteByte((byte)(v & 0xFF));
            s.WriteByte((byte)((v >> 8) & 0xFF));
        }
    }
}
